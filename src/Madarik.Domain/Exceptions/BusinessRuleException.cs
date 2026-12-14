namespace Madarik.Domain.Exceptions;

public class BusinessRuleException : Exception
{
    public string MessageEn { get; }
    public string MessageAr { get; }

    public BusinessRuleException(string messageEn, string messageAr)
        : base(messageEn)
    {
        MessageEn = messageEn;
        MessageAr = messageAr;
    }
}
