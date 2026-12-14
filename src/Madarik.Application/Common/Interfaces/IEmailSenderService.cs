namespace Madarik.Application.Common.Interfaces
{
    public interface IEmailSenderService
    {
        /// <param name="messageId">
        /// A stable Message-ID for the same message (from the outbox: the row id). If a message is rarely sent twice (the server stops between sending and saving),
        /// both copies carry the same id, so the mail server and the mail reader recognise them as one message.
        /// </param>
        Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default, string? messageId = null);
    }
}
