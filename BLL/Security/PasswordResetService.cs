using JobPortal.DAL;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace JobPortal.BLL;

public sealed class PasswordResetService(IAccountStore accounts,IAccountPasswords passwords,IPasswordResetStore resets,IDemoMail mail)
{
    // The response remains indistinguishable for missing/ineligible accounts.
    public async Task<bool> ForgotAsync(string email,CancellationToken ct)
    {
        if(!mail.Enabled)return false;
        var account=await accounts.FindByEmailAsync(email.Trim().ToLowerInvariant(),ct);
        var token=WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        if(account is not null&&(account.PasswordHash.StartsWith("b1:",StringComparison.Ordinal)
            ||account.PasswordHash.StartsWith("AQAAAA",StringComparison.Ordinal))
            &&await resets.CreateAsync(account,Digest(token),ct))
        {
            try { await mail.ResetLinkAsync(account.Email,token,ct); }
            catch(SmtpException) { /* Identical outward result on delivery failure. */ }
        }
        return true;
    }
    public Task<bool> ResetAsync(string token,string password,CancellationToken ct)
        =>NewPassword.Valid(password)?resets.UseAsync(Digest(token),passwords.Hash(password),ct):Task.FromResult(false);
    private static string Digest(string token)=>Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
}
