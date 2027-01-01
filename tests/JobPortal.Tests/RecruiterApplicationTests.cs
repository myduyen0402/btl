using Xunit;

namespace JobPortal.Tests;

public sealed class RecruiterApplicationTests
{
    [Theory]
    [InlineData("Đặng Minh An","%Đặng Minh An%")]
    [InlineData("  A%_~[  ","%A~%~_~~~[%")]
    [InlineData("   ",null)]
    public void CandidateNameUsesLiteralUnicodePattern(string name,string? expected)
        => Assert.Equal(expected,new RecruiterApplicationFilter(new(1,10),null,null,name).NamePattern);
    [Fact]
    public void InvalidPageStatusSkillAndLongNameAreRejected()
    {
        Assert.False(new RecruiterApplicationFilter(new(0,12),null,null,null).IsValid);
        Assert.False(new RecruiterApplicationFilter(new(1,101),null,null,null).IsValid);
        Assert.False(new RecruiterApplicationFilter(new(1,12),"Approved",null,null).IsValid);
        Assert.False(new RecruiterApplicationFilter(new(1,12),null,0,null).IsValid);
        Assert.False(new RecruiterApplicationFilter(new(1,12),null,null,new string('x',101)).IsValid);
        Assert.True(new RecruiterApplicationFilter(new(2,12),"Applied",1,"Nguyễn").IsValid);
    }
}
