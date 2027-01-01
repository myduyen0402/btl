using ClosedXML.Excel;
using JobPortal.Api;

namespace JobPortal.Tests;

public sealed class ApplicationExportWorkbookTests
{
    [Fact]
    public void EmptyAuthorizedWorkbookHasExactlySixHeaders()
    {
        using var input=new MemoryStream(ApplicationExportWorkbook.Write([]));
        using var book=new XLWorkbook(input);
        var ws=book.Worksheet(1);
        Assert.Equal(1,ws.LastRowUsed()!.RowNumber());
        Assert.Equal(new[]{"Họ tên","Email","Số điện thoại","Kỹ năng","Ngày nộp","Trạng thái"},
            Enumerable.Range(1,6).Select(x=>ws.Cell(1,x).GetString()).ToArray());
        Assert.Equal(6,ws.LastColumnUsed()!.ColumnNumber());
    }
    [Fact]
    public void TypedDataIsNotFormulaAndDateUsesVietnamBoundary()
    {
        var longSkills=string.Join(", ",Enumerable.Repeat("Phân tích dữ liệu & kỹ năng mềm",30));
        ExportApplicant[] data=[
            new(1,"=1+1","a@example.test","0123456789",longSkills,new DateTime(2026,12,28,16,59,59),"Applied"),
            new(2,"Đặng Minh An","b@example.test","+84912345678",null,new DateTime(2026,12,28,17,0,0),"Withdrawn"),
            new(3,"@SUM(1,2)","c@example.test","-123",null,new DateTime(2026,1,1),"Rejected")
        ];
        using var input=new MemoryStream(ApplicationExportWorkbook.Write(data));
        using var book=new XLWorkbook(input);var ws=book.Worksheet(1);
        for(var row=2;row<=4;row++)
            for(var col=1;col<=6;col++)Assert.False(ws.Cell(row,col).HasFormula);
        Assert.Equal("=1+1",ws.Cell(2,1).GetString());
        Assert.Equal("Đặng Minh An",ws.Cell(3,1).GetString());
        Assert.Equal("@SUM(1,2)",ws.Cell(4,1).GetString());
        Assert.Equal(XLDataType.Text,ws.Cell(2,3).DataType);
        Assert.Equal("0123456789",ws.Cell(2,3).GetString());
        Assert.Equal("+84912345678",ws.Cell(3,3).GetString());
        Assert.Equal(longSkills,ws.Cell(2,4).GetString());
        Assert.True(ws.Cell(2,4).Style.Alignment.WrapText);
        Assert.True(ws.Column(4).Width>40);
        Assert.Equal("",ws.Cell(3,4).GetString());
        Assert.Equal(XLDataType.DateTime,ws.Cell(2,5).DataType);
        Assert.Equal(new DateTime(2026,12,28),ws.Cell(2,5).GetDateTime());
        Assert.Equal(new DateTime(2026,12,29),ws.Cell(3,5).GetDateTime());
        Assert.Equal("dd/mm/yyyy",ws.Cell(2,5).Style.NumberFormat.Format);
        Assert.Equal(4,ws.LastRowUsed()!.RowNumber());
        Assert.Equal(6,ws.LastColumnUsed()!.ColumnNumber());
    }
    [Theory]
    [InlineData(5000)]
    [InlineData(5001)]
    public void WorkbookPreservesBoundaryRowCount(int count)
    {
        var rows=Enumerable.Range(1,count).Select(i=>new ExportApplicant(i,$"Ứng viên {i}",$"test{i}@example.test","0123456789","SQL",new DateTime(2026,12,28,16,59,59),"Applied")).ToArray();
        using var input=new MemoryStream(ApplicationExportWorkbook.Write(rows));
        using var book=new XLWorkbook(input);var ws=book.Worksheet(1);
        Assert.Equal(count+1,ws.LastRowUsed()!.RowNumber());
        Assert.Equal($"test{count}@example.test",ws.Cell(count+1,2).GetString());
        Assert.Equal(6,ws.LastColumnUsed()!.ColumnNumber());
    }
}
