using System.Buffers;
using System.Text;

namespace JobPortal.Api;

public sealed class PrivatePdfStore
{
    public const int Limit = 5 * 1024 * 1024;
    public const int RequestLimit = Limit + 64 * 1024;
    private readonly string root;
    public PrivatePdfStore(IConfiguration config, IWebHostEnvironment env)
    {
        var location = config["ResumeStorage:Path"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JobPortal", "private-resumes");
        if (!Path.IsPathFullyQualified(location)) throw new InvalidOperationException("Configure an absolute private CV path.");
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(location));
        if (IsInside(env.ContentRootPath) || IsInside(env.WebRootPath))
            throw new InvalidOperationException("CV storage must be outside the application and web root.");
    }

    private bool IsInside(string? parent)
    {
        if (string.IsNullOrWhiteSpace(parent)) return false;
        var relative = Path.GetRelativePath(Path.GetFullPath(parent),root);
        return !Path.IsPathRooted(relative) && relative!=".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
    }

    public async Task<string?> SaveAsync(Stream source,long declared,CancellationToken ct)
    {
        if (declared < 8 || declared > Limit) return null;
        var header=new byte[8];
        if (await source.ReadAtLeastAsync(header,header.Length,false,cancellationToken:ct)!=header.Length
            || !header.AsSpan(0,5).SequenceEqual("%PDF-"u8) || header[5] is not ((byte)'1' or (byte)'2')
            || header[6] != (byte)'.' || header[7] < (byte)'0' || header[7] > (byte)'9') return null;

        EnsurePrivatePath(create:true);
        var key=Guid.NewGuid().ToString("N")+".pdf";
        var path=Path.Combine(root,key);
        var success=false;
        var created=false;
        var scratch=ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            var options=new FileStreamOptions { Mode=FileMode.CreateNew,Access=FileAccess.ReadWrite,Share=FileShare.None,Options=FileOptions.Asynchronous };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            await using var dest=new FileStream(path,options);
            created=true;
            await dest.WriteAsync(header,ct);
            long size=header.Length;
            int n;
            while ((n=await source.ReadAsync(scratch.AsMemory(0,81920),ct))>0)
            {
                size+=n;
                if(size>Limit || size>declared) return null;
                await dest.WriteAsync(scratch.AsMemory(0,n),ct);
            }
            if(size!=declared) return null;
            var tail=(int)Math.Min(1024,size);
            dest.Position=size-tail;
            await dest.ReadExactlyAsync(scratch.AsMemory(0,tail),ct);
            if (!Encoding.ASCII.GetString(scratch,0,tail).TrimEnd(' ','\r','\n','\t','\f','\0')
                .EndsWith("%%EOF",StringComparison.Ordinal)) return null;
            success=true;
            return key;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch,clearArray:true);
            if(created && !success) File.Delete(path);
        }
    }

    public Stream? Open(string key)
    {
        if (!ValidKey(key) || !Directory.Exists(root)) return null;
        EnsurePrivatePath(create:false);
        var path=Path.Combine(root,key);
        try
        {
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return null;
            return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.Asynchronous);
        }
        catch(FileNotFoundException) { return null; }
    }

    public void Delete(string key)
    {
        if (ValidKey(key)) File.Delete(Path.Combine(root,key));
    }

    private void EnsurePrivatePath(bool create)
    {
        if (create && !Directory.Exists(root))
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(root);
            else Directory.CreateDirectory(root,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        }
        for(var d=new DirectoryInfo(root); d is not null; d=d.Parent)
        {
            if ((d.Attributes&FileAttributes.ReparsePoint)!=0) throw new IOException("CV storage cannot use a linked directory.");
        }
    }

    private static bool ValidKey(string key) =>
        key.Length==36 && key.EndsWith(".pdf",StringComparison.Ordinal) && Guid.TryParseExact(key[..32],"N",out _);
}


