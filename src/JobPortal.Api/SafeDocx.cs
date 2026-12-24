using System.Buffers;
using System.IO.Compression;
using System.Xml;

namespace JobPortal.Api;

// Validate the OOXML container without extracting anything or opening it in Office.
// This rejects dangerous/unsupported packages; it is a format check, not an antivirus guarantee.
internal static class SafeDocx
{
    private const int MaxEntries=512;
    private const long MaxExpanded=32L*1024*1024;
    private const long MaxPart=12L*1024*1024;
    private const string TypesNs="http://schemas.openxmlformats.org/package/2006/content-types";
    private const string RelNs="http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OfficeRel="http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const string StrictOfficeRel="http://purl.oclc.org/ooxml/officeDocument/relationships/";
    private const string WordNs="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string StrictWordNs="http://purl.oclc.org/ooxml/wordprocessingml/main";
    private const string DocumentContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";

    internal static async Task<bool> ValidateAsync(Stream source,CancellationToken ct)
    {
        var buffer=ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            using var zip=new ZipArchive(source,ZipArchiveMode.Read,leaveOpen:true);
            if(zip.Entries.Count is <3 or >MaxEntries)return false;
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long expanded=0;
            foreach(var entry in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var name=entry.FullName;
                if(!SafeName(name)||!names.Add(name)||entry.Length<0||entry.Length>MaxPart||
                    expanded+entry.Length>MaxExpanded)return false;
                // Stream all parts to enforce actual decompressed limits, not only ZIP's declared lengths.
                using var data=entry.Open();long actual=0;int size;
                while((size=await data.ReadAsync(buffer.AsMemory(0,81920),ct))>0)
                {
                    actual+=size;
                    if(actual>MaxPart||expanded+actual>MaxExpanded||actual>entry.Length)return false;
                }
                if(actual!=entry.Length)return false;
                expanded+=actual;
            }
            var types=zip.GetEntry("[Content_Types].xml");
            var rootRels=zip.GetEntry("_rels/.rels");
            var document=zip.GetEntry("word/document.xml");
            if(types is null||rootRels is null||document is null)return false;
            if(!ContentTypes(types)||!Relationships(rootRels,names,requireMain:true)||!WordDocument(document))return false;
            foreach(var entry in zip.Entries.Where(e=>e.FullName.EndsWith(".rels",StringComparison.OrdinalIgnoreCase)
                &&e.FullName!="_rels/.rels"))
            {
                ct.ThrowIfCancellationRequested();
                if(!Relationships(entry,names,requireMain:false))return false;
            }
            // Parse every XML part with DTD prohibited and a bounded depth, without evaluating fields or external targets.
            foreach(var entry in zip.Entries.Where(e=>e.FullName.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)
                &&e.FullName!="[Content_Types].xml"&&e.FullName!="word/document.xml"))
            {
                ct.ThrowIfCancellationRequested();
                using var data=entry.Open();using var xml=Reader(data);
                while(xml.Read())if(xml.Depth>128)return false;
            }
            return true;
        }
        catch(Exception e) when(e is InvalidDataException or NotSupportedException or XmlException or ArgumentException or IOException)
        {return false;}
        finally{ArrayPool<byte>.Shared.Return(buffer,clearArray:true);}
    }

    private static bool SafeName(string name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>240||name.StartsWith('/')||name.Contains('\\')||name.Contains(':')||
            name.Any(char.IsControl))return false;
        var parts=name.TrimEnd('/').Split('/');
        if(parts.Any(x=>x is "" or "." or ".."))return false;
        var lower=name.ToLowerInvariant();
        if(lower.Contains("vbaproject")||lower.Contains("/activex/")||lower.Contains("/embeddings/"))return false;
        return Path.GetExtension(lower) is not (".exe" or ".dll" or ".bat" or ".cmd" or ".msi" or ".js" or ".vbs" or ".ps1" or ".scr" or ".hta" or ".docm") && (Path.GetExtension(lower)!=".bin" || lower.StartsWith("word/printersettings/",StringComparison.Ordinal));
    }

    private static XmlReader Reader(Stream input)=>XmlReader.Create(input,new XmlReaderSettings
    {
        DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=MaxPart,
        IgnoreComments=true,IgnoreProcessingInstructions=true
    });

    private static bool ContentTypes(ZipArchiveEntry entry)
    {
        using var data=entry.Open();using var xml=Reader(data);
        var root=false;var document=false;
        while(xml.Read())
        {
            if(xml.Depth>64)return false;
            if(xml.NodeType!=XmlNodeType.Element)continue;
            if(xml.Depth==0)
            {
                root=xml.LocalName=="Types"&&xml.NamespaceURI==TypesNs;
                if(!root)return false;
            }
            if(xml.Depth==1&&xml.NamespaceURI==TypesNs)
            {
                var type=xml.GetAttribute("ContentType")??"";
                if(type.Contains("macroEnabled",StringComparison.OrdinalIgnoreCase)||type.Contains("vba",StringComparison.OrdinalIgnoreCase)||
                   type.Contains("activeX",StringComparison.OrdinalIgnoreCase)||type.Contains("oleObject",StringComparison.OrdinalIgnoreCase))return false;
                if(xml.LocalName=="Override"&&xml.GetAttribute("PartName")=="/word/document.xml")
                {
                    if(document||type!=DocumentContentType)return false;
                    document=true;
                }
            }
        }
        return root&&document;
    }

    private static bool Relationships(ZipArchiveEntry entry,HashSet<string> names,bool requireMain)
    {
        using var data=entry.Open();using var xml=Reader(data);
        var root=false;var main=false;var ids=new HashSet<string>(StringComparer.Ordinal);
        while(xml.Read())
        {
            if(xml.Depth>64)return false;
            if(xml.NodeType!=XmlNodeType.Element)continue;
            if(xml.Depth==0)
            {
                root=xml.LocalName=="Relationships"&&xml.NamespaceURI==RelNs;
                if(!root)return false;
            }
            if(xml.Depth!=1||xml.LocalName!="Relationship"||xml.NamespaceURI!=RelNs)continue;
            var type=xml.GetAttribute("Type")??"";var target=xml.GetAttribute("Target")??"";
            var id=xml.GetAttribute("Id")??"";var mode=xml.GetAttribute("TargetMode")??"Internal";
            if(id.Length==0||!ids.Add(id)||type.Length==0||target.Length==0)return false;
            if(mode=="External")
            {
                // Ordinary portfolio/email hyperlinks are permitted. Never load targets or allow external templates/objects.
                if(type is not (OfficeRel+"hyperlink" or StrictOfficeRel+"hyperlink")||!Uri.TryCreate(target,UriKind.Absolute,out var url)||
                    url.Scheme is not ("http" or "https" or "mailto"))return false;
            }
            else if(mode!="Internal"||!ValidInternalTarget(entry.FullName,target,names))return false;
            if((type is OfficeRel+"officeDocument" or StrictOfficeRel+"officeDocument")&&requireMain)
            {
                if(main||mode!="Internal"||target is not ("word/document.xml" or "/word/document.xml"))return false;
                main=true;
            }
            if(type.EndsWith("/oleObject",StringComparison.Ordinal)||type.EndsWith("/package",StringComparison.Ordinal)||
                type.EndsWith("/aFChunk",StringComparison.Ordinal)||type.EndsWith("/attachedTemplate",StringComparison.Ordinal)||
                type.Contains("vba",StringComparison.OrdinalIgnoreCase)||type.Contains("activeX",StringComparison.OrdinalIgnoreCase))return false;
        }
        return root&&(!requireMain||main);
    }

    private static bool ValidInternalTarget(string relationshipPart,string target,HashSet<string> names)
    {
        string decoded;
        try{decoded=Uri.UnescapeDataString(target);}catch(UriFormatException){return false;}
        if(decoded.Length==0||decoded.StartsWith("//")||decoded.Contains(':')||decoded.Contains('\\')||
            decoded.Contains('?')||decoded.Contains('#')||decoded.Any(char.IsControl))return false;
        var parts=new List<string>();
        if(!decoded.StartsWith('/'))
        {
            var index=relationshipPart.LastIndexOf("_rels/",StringComparison.Ordinal);
            if(index<0)return false;
            parts.AddRange(relationshipPart[..index].TrimEnd('/').Split('/',StringSplitOptions.RemoveEmptyEntries));
        }
        foreach(var part in decoded.TrimStart('/').Split('/'))
        {
            if(part==".."){if(parts.Count==0)return false;parts.RemoveAt(parts.Count-1);}
            else if(part==".")continue;
            else if(part.Length==0)return false;
            else parts.Add(part);
        }
        return names.Contains(string.Join('/',parts));
    }
    private static bool WordDocument(ZipArchiveEntry entry)
    {
        using var data=entry.Open();using var xml=Reader(data);
        string? ns=null;var body=false;
        while(xml.Read())
        {
            if(xml.Depth>128)return false;
            if(xml.NodeType!=XmlNodeType.Element)continue;
            if(xml.Depth==0)
            {
                if(xml.LocalName!="document"||xml.NamespaceURI is not (WordNs or StrictWordNs))return false;
                ns=xml.NamespaceURI;
            }
            if(xml.Depth==1&&xml.LocalName=="body"&&xml.NamespaceURI==ns){if(body)return false;body=true;}
            if(xml.NamespaceURI==ns&&xml.LocalName is ("altChunk" or "object" or "control"))return false;
        }
        return ns is not null&&body;
    }
}

