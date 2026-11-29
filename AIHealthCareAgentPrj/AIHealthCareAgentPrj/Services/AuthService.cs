using AIHealthCareAgentPrj.Data;
using Microsoft.EntityFrameworkCore;

namespace AIHealthCareAgentPrj.Services;

public class AuthService(ApplicationDbContext dbContext)
{
    public async Task<(bool Success, string Message, AppUser? User)> RegisterAsync(string fullName, string email, string password)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();

        var existingUser = await dbContext.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail);
        if (existingUser is not null)
        {
            return (false, "Email is already registered.", null);
        }

        var user = new AppUser
        {
            FullName = fullName.Trim(),
            Email = normalizedEmail,
            Type ="User"
        };

        user.Password = password;

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();

        return (true, "Account created successfully.", user);
    }

    public async Task<(bool Success, string Message, AppUser? User)> SignInAsync(string email, string password)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();

        var user = await dbContext.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail);
        if (user is null)
        {
            return (false, "Invalid email or password.", null);
        }

        if (user.Password != password)
        {
            return (false, "Invalid email or password.", null);
        }

        return (true, "Signed in successfully.", user);
    }
}
