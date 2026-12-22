using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace AurqythGuard.Infrastructure.Storage;

/// <summary>ClamAV clamd INSTREAM scanner. Fails closed when the scanner is unavailable.</summary>
public sealed class ClamAvEmployeeDocumentScanner(IConfiguration configuration) : IEmployeeDocumentScanner
{
    public async Task<bool> IsCleanAsync(Stream content, CancellationToken cancellationToken)
    {
        var host = configuration["Documents:MalwareScan:Host"];
        var port = int.TryParse(configuration["Documents:MalwareScan:Port"], out var configuredPort)
            ? configuredPort : 3310;
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535)
            throw new DocumentScannerUnavailableException("ClamAV host and valid port are required.");

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, cancellationToken);
            await using var network = client.GetStream();
            await network.WriteAsync(Encoding.ASCII.GetBytes("zINSTREAM\0"), cancellationToken);

            var buffer = new byte[64 * 1024];
            while (true)
            {
                var read = await content.ReadAsync(buffer.AsMemory(), cancellationToken);
                if (read == 0) break;
                var size = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(size, read);
                await network.WriteAsync(size, cancellationToken);
                await network.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            await network.WriteAsync(new byte[4], cancellationToken);
            await network.FlushAsync(cancellationToken);
            using var response = new MemoryStream();
            var one = new byte[1];
            while (response.Length < 4096)
            {
                var read = await network.ReadAsync(one.AsMemory(), cancellationToken);
                if (read == 0) break;
                if (one[0] == 0 || one[0] == (byte)'\n') break;
                response.WriteByte(one[0]);
            }
            var result = Encoding.UTF8.GetString(response.ToArray()).Trim();
            if (result.EndsWith(" OK", StringComparison.Ordinal)) return true;
            if (result.Contains(" FOUND", StringComparison.Ordinal)) return false;
            throw new IOException("ClamAV returned an invalid or incomplete scan response.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DocumentScannerUnavailableException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DocumentScannerUnavailableException("The document malware scanner is unavailable.", ex);
        }
    }
}
