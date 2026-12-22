using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AurqythGuard.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;

namespace AurqythGuard.UnitTests;

public sealed class DocumentScanningTests
{
    [Theory]
    [InlineData("stream: OK", true)]
    [InlineData("stream: Eicar-Test-Signature FOUND", false)]
    public async Task ClamAvScanner_InterpretsCleanAndInfectedResponses(string response, bool expected)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var command = new List<byte>();
            var single = new byte[1];
            while (await stream.ReadAsync(single) == 1)
            {
                if (single[0] == 0) break;
                command.Add(single[0]);
            }
            Assert.Equal("zINSTREAM", Encoding.ASCII.GetString(command.ToArray()));

            var sizeBytes = new byte[4];
            while (true)
            {
                await ReadExactly(stream, sizeBytes);
                var size = BinaryPrimitives.ReadInt32BigEndian(sizeBytes);
                if (size == 0) break;
                var remaining = new byte[size];
                await ReadExactly(stream, remaining);
            }
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response + "\0"));
        });

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Documents:MalwareScan:Host"] = "127.0.0.1",
            ["Documents:MalwareScan:Port"] = port.ToString()
        }).Build();
        var scanner = new ClamAvEmployeeDocumentScanner(config);
        await using var payload = new MemoryStream(Encoding.UTF8.GetBytes("bounded document bytes"));

        Assert.Equal(expected, await scanner.IsCleanAsync(payload, CancellationToken.None));
        await server;
    }

    [Fact]
    public async Task ClamAvScanner_FailsClosedWhenServiceCannotBeReached()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Documents:MalwareScan:Host"] = "127.0.0.1",
            ["Documents:MalwareScan:Port"] = port.ToString()
        }).Build();
        var scanner = new ClamAvEmployeeDocumentScanner(config);
        await using var payload = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<DocumentScannerUnavailableException>(() =>
            scanner.IsCleanAsync(payload, CancellationToken.None));
    }

    [Fact]
    public async Task ScanningStorage_RejectsContentLargerThanDeclaredLength()
    {
        var backend = new MemoryStorageBackend();
        var storage = new ScanningEmployeeDocumentStorage(backend, new FixedScanner(true));
        await using var payload = new MemoryStream(Encoding.UTF8.GetBytes("more bytes than declared"));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            storage.SaveAsync(payload, 3, CancellationToken.None));
        Assert.Equal(0, backend.SaveCount);
    }

    [Fact]
    public async Task ScanningStorage_DoesNotPersistInfectedOrUnscannableUploads()
    {
        var backend = new MemoryStorageBackend();
        var infectedScanner = new FixedScanner(false);
        var infectedStorage = new ScanningEmployeeDocumentStorage(backend, infectedScanner);
        await using var payload = new MemoryStream(Encoding.UTF8.GetBytes("infected"));
        await Assert.ThrowsAsync<DocumentMalwareDetectedException>(() =>
            infectedStorage.SaveAsync(payload, payload.Length, CancellationToken.None));
        Assert.Equal(0, backend.SaveCount);

        var unavailableStorage = new ScanningEmployeeDocumentStorage(backend,
            new ThrowingScanner());
        await using var unavailablePayload = new MemoryStream(Encoding.UTF8.GetBytes("unknown"));
        await Assert.ThrowsAsync<DocumentScannerUnavailableException>(() =>
            unavailableStorage.SaveAsync(unavailablePayload, unavailablePayload.Length, CancellationToken.None));
        Assert.Equal(0, backend.SaveCount);
    }

    private static async Task ReadExactly(Stream stream, byte[] buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset));
            if (read == 0) throw new EndOfStreamException();
            offset += read;
        }
    }

    private sealed class FixedScanner(bool clean) : IEmployeeDocumentScanner
    {
        public Task<bool> IsCleanAsync(Stream content, CancellationToken cancellationToken) =>
            Task.FromResult(clean);
    }

    private sealed class ThrowingScanner : IEmployeeDocumentScanner
    {
        public Task<bool> IsCleanAsync(Stream content, CancellationToken cancellationToken) =>
            throw new DocumentScannerUnavailableException("test scanner offline");
    }

    private sealed class MemoryStorageBackend : IEmployeeDocumentStorageBackend
    {
        public int SaveCount { get; private set; }
        public Task<string> SaveAsync(Stream content, long length, CancellationToken cancellationToken)
        {
            SaveCount++;
            return Task.FromResult(Guid.NewGuid().ToString("N") + ".bin");
        }
        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(null);
        public Task DeleteAsync(string key, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
