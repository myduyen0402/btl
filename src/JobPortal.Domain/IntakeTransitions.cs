namespace JobPortal.Domain;

public enum ApplicationEvent
{
    Screen, Reject, Withdraw, InterviewBooked, OfferSent, OfferAccepted
}

public static class IntakeTransitions
{
    // Booking, offer sending and acceptance are domain events, not generic status writes.
    // Their callers must persist the underlying record in the same transaction.
    public static string? Next(string from, ApplicationEvent action, bool passedInterview = false) =>
        (from, action) switch
        {
            ("Applied", ApplicationEvent.Screen) => "Screening",
            ("Screening", ApplicationEvent.InterviewBooked) => "Interview",
            ("Interview", ApplicationEvent.OfferSent) when passedInterview => "Offer",
            ("Offer", ApplicationEvent.OfferAccepted) => "Hired",
            ("Applied" or "Screening" or "Interview" or "Offer", ApplicationEvent.Reject) => "Rejected",
            ("Applied" or "Screening" or "Interview" or "Offer", ApplicationEvent.Withdraw) => "Withdrawn",
            _ => null
        };
}
