namespace Madarik.Domain.Exceptions;

public sealed class PaymentRequiredException : BusinessRuleException
{
    public Guid CourseId { get; }
    public decimal Price { get; }

    public PaymentRequiredException(Guid courseId, decimal price)
        : base(
            $"Payment of the course fee (${price:0.##}) is required before enrolling in this course.",
            $"يتطلب الالتحاق بهذه الدورة دفع سعرها (${price:0.##}) أولاً.")
    {
        CourseId = courseId;
        Price = price;
    }
}
