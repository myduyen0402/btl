using JobPortal.Model;

namespace JobPortal.BLL;

public interface IAccountPasswords
{
    string Hash(string password);
    bool Verify(string? hash, string password, out bool needsRehash);
}
