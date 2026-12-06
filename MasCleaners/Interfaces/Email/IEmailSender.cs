namespace MasCleaners.Interfaces.Email
{
    public interface IEmailSender
    {
        Task SendAsync(
           string recipient,
           string subject,
           string htmlBody);
    }
}
