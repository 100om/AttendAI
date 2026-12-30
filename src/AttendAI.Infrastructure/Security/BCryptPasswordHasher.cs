using AttendAI.Application.Auth;

namespace AttendAI.Infrastructure.Security;

/// <summary>Uses the "enhanced" variant, which removes BCrypt's 72-byte password limit.</summary>
internal sealed class BCryptPasswordHasher : IPasswordHasher
{
    public string Hash(string password) => BCrypt.Net.BCrypt.EnhancedHashPassword(password);
    public bool Verify(string password, string hash) => BCrypt.Net.BCrypt.EnhancedVerify(password, hash);
}
