using Microsoft.Extensions.Configuration;

namespace AurqythGuard.Infrastructure.Storage;

public sealed class LocalEmployeeDocumentStorage : IEmployeeDocumentStorageBackend
{
    private readonly string _root;
    public LocalEmployeeDocumentStorage(IConfiguration configuration)
    {
        _root=Path.GetFullPath(configuration["Documents:Root"] ?? Path.Combine(AppContext.BaseDirectory,"App_Data","documents"));
        Directory.CreateDirectory(_root);
    }
    public async Task<string> SaveAsync(Stream content,long length,CancellationToken cancellationToken)
    {
        if(length<=0||length>25*1024*1024)throw new ArgumentOutOfRangeException(nameof(length));
        var key=Guid.NewGuid().ToString("N")+".bin";
        var path=Resolve(key);
        await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,FileOptions.Asynchronous|FileOptions.WriteThrough);
        await content.CopyToAsync(output,cancellationToken);
        if(output.Length!=length){output.Close();File.Delete(path);throw new InvalidDataException("Uploaded document length mismatch.");}
        await output.FlushAsync(cancellationToken);
        return key;
    }
    public Task<Stream?> OpenReadAsync(string key,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path=Resolve(key);
        if(!File.Exists(path))return Task.FromResult<Stream?>(null);
        Stream stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,81920,FileOptions.Asynchronous|FileOptions.SequentialScan);
        return Task.FromResult<Stream?>(stream);
    }
    public Task DeleteAsync(string key,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path=Resolve(key);
        if(File.Exists(path))File.Delete(path);
        return Task.CompletedTask;
    }
    private string Resolve(string key)
    {
        if(string.IsNullOrWhiteSpace(key)||Path.GetFileName(key)!=key||!key.EndsWith(".bin",StringComparison.Ordinal))throw new InvalidOperationException("Invalid document storage key.");
        var path=Path.GetFullPath(Path.Combine(_root,key));
        if(!path.StartsWith(_root+Path.DirectorySeparatorChar,StringComparison.Ordinal))throw new InvalidOperationException("Invalid document path.");
        return path;
    }
}
