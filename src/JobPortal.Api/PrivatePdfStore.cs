using System.Buffers;
using System.Text;

namespace JobPortal.Api;

// Keep the original public type and PDF overload for all existing services/tests; the store also validates DOCX.
public sealed class PrivatePdfStore
{
    public const int Limit = 5 * 1024 * 1024;
    public const int RequestLimit = Limit + 64 * 1024;
    public const string PdfContentType="application/pdf";
    public const string DocxContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document";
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

    public Task<string?> SaveAsync(Stream source,long declared,CancellationToken ct) => SaveAsync(source,declared,".pdf",ct);

    public async Task<string?> SaveAsync(Stream source,long declared,string extension,CancellationToken ct)
    {
        if (declared < 8 || declared > Limit || extension is not (".pdf" or ".docx")) return null;
        var header=new byte[8];
        if(await source.ReadAtLeastAsync(header,header.Length,false,cancellationToken:ct)!=header.Length)return null;
        if(extension==".pdf" && (!header.AsSpan(0,5).SequenceEqual("%PDF-"u8) || header[5] is not ((byte)'1' or (byte)'2')
            || header[6] != (byte)'.' || header[7] < (byte)'0' || header[7] > (byte)'9')) return null;
        if(extension==".docx" && !header.AsSpan(0,4).SequenceEqual(new byte[]{0x50,0x4B,0x03,0x04}))return null;

        EnsurePrivatePath(create:true);
        var key=Guid.NewGuid().ToString("N")+extension;
        var path=Path.Combine(root,key);
        var success=false;var created=false;
        var scratch=ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            var options=new FileStreamOptions { Mode=FileMode.CreateNew,Access=FileAccess.ReadWrite,Share=FileShare.None,Options=FileOptions.Asynchronous };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            await using var dest=new FileStream(path,options);
            created=true;await dest.WriteAsync(header,ct);
            long size=header.Length;int n;
            while ((n=await source.ReadAsync(scratch.AsMemory(0,81920),ct))>0)
            {
                size+=n;
                if(size>Limit || size>declared) return null;
                await dest.WriteAsync(scratch.AsMemory(0,n),ct);
            }
            if(size!=declared) return null;
            if(extension==".pdf")
            {
                var tail=(int)Math.Min(1024,size);dest.Position=size-tail;
                await dest.ReadExactlyAsync(scratch.AsMemory(0,tail),ct);
                if(!Encoding.ASCII.GetString(scratch,0,tail).TrimEnd(' ','\r','\n','\t','\f','\0').EndsWith("%%EOF",StringComparison.Ordinal))return null;
            }
            else
            {
                dest.Position=0;
                if(!await SafeDocx.ValidateAsync(dest,ct))return null;
            }
            success=true;return key;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch,clearArray:true);
            if(created&&!success)Delete(key);
        }
    }

    public Stream? Open(string key)
    {
        if (!ValidKey(key) || !Directory.Exists(root)) return null;
        try
        {
            EnsurePrivatePath(create:false);
            var path=Path.Combine(root,key);
            if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)return null;
            return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.Asynchronous);
        }
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }

    public Stream? OpenVerified(string key,long expectedBytes,string contentType)
    {
        if(expectedBytes<1 || expectedBytes>Limit || !ContentTypeMatches(key,contentType))return null;
        var file=Open(key);
        if(file is null)return null;
        try{if(file.Length==expectedBytes)return file;}catch(IOException) { }
        file.Dispose();return null;
    }

    public bool Exists(string key,long expectedBytes,string contentType)
    {
        using var file=OpenVerified(key,expectedBytes,contentType);
        return file is not null;
    }

    // Only for a freshly generated key whose metadata was definitely not committed.
    public void Delete(string key)
    {
        if(!ValidKey(key)||!Directory.Exists(root))return;
        try
        {
            EnsurePrivatePath(create:false);
            var path=Path.Combine(root,key);
            if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))==0)File.Delete(path);
        }
        catch(FileNotFoundException) { }
        catch(DirectoryNotFoundException) { }
    }

    private void EnsurePrivatePath(bool create)
    {
        // Check existing ancestors before creation, then check every parent again; never allow reparse-point storage.
        for(var d=new DirectoryInfo(root);d is not null;d=d.Parent)
            if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("CV storage cannot use a linked directory.");
        if(create&&!Directory.Exists(root))
        {
            if(OperatingSystem.IsWindows())Directory.CreateDirectory(root);
            else Directory.CreateDirectory(root,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        }
        for(var d=new DirectoryInfo(root);d is not null;d=d.Parent)
            if((d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("CV storage cannot use a linked directory.");
    }

    private static bool ContentTypeMatches(string key,string contentType) =>
        ValidKey(key) && (key.EndsWith(".pdf",StringComparison.Ordinal)?contentType==PdfContentType:contentType==DocxContentType);

    private static bool ValidKey(string key) =>
        (key.Length==36&&key.EndsWith(".pdf",StringComparison.Ordinal) || key.Length==37&&key.EndsWith(".docx",StringComparison.Ordinal))
        && Guid.TryParseExact(key[..32],"N",out _);
}

