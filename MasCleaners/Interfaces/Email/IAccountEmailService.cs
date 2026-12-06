namespace MasCleaners.Interfaces.Email
{
    public interface IAccountEmailService
    {
        Task SendEmailConfirmationAsync(
    string email,
    string confirmationLink);

        Task SendPasswordResetAsync(
            string email,
            string resetLink);

        Task SendPasswordChangedNotificationAsync(
            string email,
            string customerName);

        Task SendEmailChangeConfirmationAsync(
            string newEmail,
            string confirmationLink);

        Task SendAccountEmailChangedNotificationAsync(
            string email,
            string customerName);
    }
}
