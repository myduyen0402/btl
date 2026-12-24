using JobPortal.Application;
using JobPortal.Domain;

namespace JobPortal.Tests;

public sealed class ApplicationIntakeTests
{
    [Theory]
    [InlineData("Applied",ApplicationEvent.Screen,"Screening")]
    [InlineData("Screening",ApplicationEvent.InterviewBooked,"Interview")]
    [InlineData("Interview",ApplicationEvent.OfferSent,"Offer")]
    [InlineData("Offer",ApplicationEvent.OfferAccepted,"Hired")]
    [InlineData("Applied",ApplicationEvent.Reject,"Rejected")]
    [InlineData("Screening",ApplicationEvent.Reject,"Rejected")]
    [InlineData("Interview",ApplicationEvent.Reject,"Rejected")]
    [InlineData("Offer",ApplicationEvent.Reject,"Rejected")]
    [InlineData("Applied",ApplicationEvent.Withdraw,"Withdrawn")]
    [InlineData("Screening",ApplicationEvent.Withdraw,"Withdrawn")]
    [InlineData("Interview",ApplicationEvent.Withdraw,"Withdrawn")]
    [InlineData("Offer",ApplicationEvent.Withdraw,"Withdrawn")]
    public void LegalEvents(string from,ApplicationEvent action,string to)=>
        Assert.Equal(to,IntakeTransitions.Next(from,action,true));
    [Theory]
    [InlineData("Applied",ApplicationEvent.OfferSent)]
    [InlineData("Applied",ApplicationEvent.InterviewBooked)]
    [InlineData("Screening",ApplicationEvent.OfferSent)]
    [InlineData("Interview",ApplicationEvent.Screen)]
    [InlineData("Hired",ApplicationEvent.Withdraw)]
    [InlineData("Rejected",ApplicationEvent.Screen)]
    [InlineData("Withdrawn",ApplicationEvent.Reject)]
    [InlineData("Interview",ApplicationEvent.OfferAccepted)]
    public void IllegalEvents(string from,ApplicationEvent action)=>Assert.Null(IntakeTransitions.Next(from,action,true));
    [Fact]public void PassedInterviewMandatory()=>Assert.Null(IntakeTransitions.Next("Interview",ApplicationEvent.OfferSent));
    [Fact]public void RequestValidation()
    {
        Assert.NotNull(IntakeRules.Validate(true,ApplicationEvent.Reject,new(new byte[8]," ")));
        Assert.NotNull(IntakeRules.Validate(true,ApplicationEvent.Screen,new(new byte[7],null)));
        Assert.NotNull(IntakeRules.Validate(false,ApplicationEvent.Screen,new(new byte[8],null)));
        Assert.NotNull(IntakeRules.Validate(true,ApplicationEvent.InterviewBooked,new(new byte[8],null)));
        Assert.NotNull(IntakeRules.Validate(false,ApplicationEvent.Withdraw,new(new byte[8],new string('x',256))));
        Assert.Null(IntakeRules.Validate(true,ApplicationEvent.Reject,new(new byte[8],"Không phù hợp")));
        Assert.Null(IntakeRules.Validate(false,ApplicationEvent.Withdraw,new(new byte[8],null)));
    }
}
