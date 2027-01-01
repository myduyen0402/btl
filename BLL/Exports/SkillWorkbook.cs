using System.IO.Compression;
using ClosedXML.Excel;
using JobPortal.Model;
using JobPortal.DAL;

namespace JobPortal.BLL;

public static class SkillWorkbook
{
    public const int MaxBytes = 5 * 1024 * 1024;
    private const int MaxExpanded = 24 * 1024 * 1024;
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static byte[] Template()
    {
        using var document = new XLWorkbook();
        var sheet = document.AddWorksheet("Skills");
        sheet.Cell(1, 1).Value = "Name";
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Column(1).Width = 42;
        sheet.Column(1).Style.NumberFormat.Format = "@";
        using var data = new MemoryStream();
        document.SaveAs(data);
        return data.ToArray();
    }

    public static IReadOnlyList<SkillImportInput> Read(Stream data)
    {
        if (!data.CanSeek || data.Length is < 1 or > MaxBytes)
            throw new InvalidDataException("File phải có dung lượng tối đa 5 MB.");
        using (var zip = new ZipArchive(data, ZipArchiveMode.Read, leaveOpen: true))
        {
            if (zip.Entries.Count > 200 || zip.Entries.Sum(e => e.Length) > MaxExpanded ||
                zip.Entries.Any(e => e.FullName.Contains("externalLinks", StringComparison.OrdinalIgnoreCase) ||
                    e.FullName.Contains("vbaProject", StringComparison.OrdinalIgnoreCase) ||
                    e.FullName.Contains("embeddings", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("File Excel quá lớn hoặc có liên kết/macro không hỗ trợ.");
            if (zip.GetEntry("xl/workbook.xml") is null) throw new InvalidDataException("Cần file Excel .xlsx.");
        }
        data.Position = 0;
        using var workbook = new XLWorkbook(data);
        if (workbook.Worksheets.Count != 1) throw new InvalidDataException("Chỉ sử dụng một sheet từ file mẫu.");
        var sheet = workbook.Worksheet(1);
        var header = sheet.Cell(1, 1);
        if (header.HasFormula || header.DataType != XLDataType.Text ||
            !string.Equals(header.GetString().Trim(), "Name", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Cột A phải có tiêu đề Name.");
        var last = sheet.LastRowUsed()?.RowNumber() ?? 1;
        if (last is < 2 or > 501) throw new InvalidDataException("Cần từ 1 đến 500 dòng kỹ năng.");
        if ((sheet.LastColumnUsed()?.ColumnNumber() ?? 1) > 1)
            throw new InvalidDataException("File chỉ được chứa cột Name.");
        var rows = new List<SkillImportInput>(last - 1);
        for (var row = 2; row <= last; row++)
        {
            var cell = sheet.Cell(row, 1);
            if (cell.HasFormula) rows.Add(new(row, null, "Không chấp nhận công thức."));
            else if (cell.IsEmpty()) rows.Add(new(row, null, "Thiếu tên kỹ năng."));
            else if (cell.DataType != XLDataType.Text) rows.Add(new(row, null, "Tên kỹ năng phải là văn bản."));
            else
            {
                var name = cell.GetString().Trim();
                rows.Add(new(row, name.Length > 100 ? name[..100] : name,
                    string.IsNullOrWhiteSpace(name) ? "Thiếu tên kỹ năng." :
                    name.Length > 100 || name.Any(char.IsControl) ? "Tên kỹ năng không hợp lệ (tối đa 100 ký tự)." : null));
            }
        }
        return rows;
    }
}
