using ClosedXML.Excel;
using JobPortal.Model;
using JobPortal.DAL;

namespace JobPortal.BLL;

public static class ApplicationExportWorkbook
{
    public const int ImmediateLimit=5000;
    public const int MaxResultBytes=64*1024*1024;
    public const string ContentType=SkillWorkbook.ContentType;
    private static readonly string[] Headers=["Họ tên","Email","Số điện thoại","Kỹ năng","Ngày nộp","Trạng thái"];
    private static readonly double[] Widths=[32,38,22,56,16,18];
    // SQL stores UTC. Submission date is a calendar date in Vietnam (UTC+07:00),
    // not a locale-dependent string or implicit server local time.
    public static DateTime SubmissionDate(DateTime appliedAt)
        => DateTime.SpecifyKind(appliedAt,DateTimeKind.Utc).AddHours(7).Date;

    public static byte[] Write(IReadOnlyList<ExportApplicant> rows)
    {
        using var book=new XLWorkbook();
        const int rowsPerSheet=1_048_575;
        var offset=0;var sheetNumber=1;
        do
        {
            var sheet=book.AddWorksheet(sheetNumber==1?"Ứng viên":$"Ứng viên {sheetNumber}");
            for(var col=1;col<=Headers.Length;col++)
            {
                sheet.Cell(1,col).Value=Headers[col-1];
                sheet.Column(col).Width=Widths[col-1];
                sheet.Column(col).Style.NumberFormat.Format=col==5?"dd/mm/yyyy":"@";
                sheet.Column(col).Style.Alignment.WrapText=col==4;
            }
            var heading=sheet.Range(1,1,1,6);
            heading.Style.Font.Bold=true;
            heading.Style.Fill.BackgroundColor=XLColor.FromHtml("#DDEBF7");
            sheet.SheetView.FreezeRows(1);
            var count=Math.Min(rows.Count-offset,rowsPerSheet);
            for(var n=0;n<count;n++)
            {
                var item=rows[offset+n];var row=n+2;
                WriteText(sheet.Cell(row,1),item.FullName);
                WriteText(sheet.Cell(row,2),item.Email);
                WriteText(sheet.Cell(row,3),item.Phone);
                WriteText(sheet.Cell(row,4),item.Skills);
                sheet.Cell(row,5).Value=SubmissionDate(item.AppliedAt);
                WriteText(sheet.Cell(row,6),item.Status);
                // Fixed widths + deterministic height estimate avoid font measurement on Linux;
                // long values remain intact and wrapped (no clipping/truncation in data).
                if(item.Skills is {Length:>52})
                    sheet.Row(row).Height=Math.Min(409,15*Math.Ceiling(item.Skills.Length/52.0)+3);
            }
            offset+=count;sheetNumber++;
        }while(offset<rows.Count);
        using var output=new MemoryStream();book.SaveAs(output);
        if(output.Length>MaxResultBytes)throw new InvalidDataException("Workbook exceeds the configured 64 MiB result limit.");
        return output.ToArray();
    }
    private static void WriteText(IXLCell cell,string? text)
    {
        // Assign typed text, not FormulaA1/FormulaR1C1. Leading zeros, +, =, @ and Unicode
        // must remain data. If Excel's documented cell limit is exceeded, fail rather than truncate.
        if(text is {Length:>32767})throw new InvalidDataException("A field exceeds the Excel cell limit.");
        if(text is not null)cell.Value=text;
    }
}
