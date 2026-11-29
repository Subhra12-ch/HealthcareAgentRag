namespace AIHealthCareAgentPrj.Services;

public class UserSession
{
    public int? UserId { get; private set; }
    public string? FullName { get; private set; }
    public string? Email { get; private set; }

    public bool IsAuthenticated => UserId.HasValue;

    public event Action? Changed;

    public void SignIn(int userId, string fullName, string email)
    {
        UserId = userId;
        FullName = fullName;
        Email = email;
        NotifyChanged();
    }

    public void SignOut()
    {
        UserId = null;
        FullName = null;
        Email = null;
        NotifyChanged();
    }

    private void NotifyChanged() => Changed?.Invoke();
}
