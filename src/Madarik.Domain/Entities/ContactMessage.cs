using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities
{
    /// <summary>
    /// One inbox for visitors and signed-in students. Every message has a status: New, then Replied once the
    /// staff answer, then Closed; a Closed message takes no further reply (the student writes a new message instead).
    /// </summary>
    public sealed class ContactMessage : AuditableEntity, IErasablePersonalData
    {
        public string FullName { get; private set; } = string.Empty;
        public string Phone { get; private set; } = string.Empty;
        public string Email { get; private set; } = string.Empty;
        public string Subject { get; private set; } = string.Empty;
        public string Message { get; private set; } = string.Empty;
        public bool IsRead { get; private set; }

        /// <summary>The signed-in sender (from the session, never the form); null for a visitor. A plain column, not a foreign key.</summary>
        public string? SenderUserId { get; private set; }
        public ContactMessageTopic Topic { get; private set; } = ContactMessageTopic.Other;
        /// <summary>Only ever the sender's own paid order (checked by the handler); a visitor's message never has one.</summary>
        public Guid? OrderId { get; private set; }
        public ContactMessageStatus Status { get; private set; } = ContactMessageStatus.New;
        public DateTime? ClosedAtUtc { get; private set; }

        private ContactMessage() { }

        public ContactMessage(string fullName, string phone, string email, string subject, string message)
        {
            FullName = fullName.Trim();
            Phone = phone.Trim();
            Email = email.Trim();
            Subject = subject.Trim();
            Message = message.Trim();
        }

        /// <summary>A message from a signed-in student, optionally about one of their orders.</summary>
        public static ContactMessage FromStudent(
            string senderUserId, string fullName, string email, string subject, string message,
            ContactMessageTopic topic, Guid? orderId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(senderUserId);
            if (orderId == Guid.Empty)
                throw new ArgumentException("An order link needs a real order id.", nameof(orderId));

            return new ContactMessage(fullName, string.Empty, email, subject, message)
            {
                SenderUserId = senderUserId.Trim(),
                Topic = topic,
                OrderId = orderId
            };
        }

        public bool IsClosed => Status == ContactMessageStatus.Closed;

        public void MarkAsRead() => IsRead = true;

        /// <summary>A staff reply was sent (or a refund made from the message): New becomes Replied, Replied stays.</summary>
        public void MarkReplied()
        {
            if (IsClosed)
                throw new BusinessRuleException(
                    "This message is closed, so it takes no reply.",
                    "هذه الرسالة مغلقة، فلا يُرد عليها.");
            Status = ContactMessageStatus.Replied;
        }

        /// <summary>Closing twice keeps the first closing time.</summary>
        public void Close(DateTime nowUtc)
        {
            if (IsClosed)
                return;
            Status = ContactMessageStatus.Closed;
            ClosedAtUtc = nowUtc;
        }

        /// <summary>Matched by the account (sender id) or the email of the deleted account; the whole message is personal data, so it is emptied and deleted.</summary>
        public void ErasePersonalData(string tombstoneUserId)
        {
            FullName = ErasedPerson.Name;
            Phone = string.Empty;
            Email = ErasedPerson.Email;
            Subject = string.Empty;
            Message = string.Empty;
            if (SenderUserId is not null)
                SenderUserId = tombstoneUserId;
            MarkDeleted();
        }
    }
}
