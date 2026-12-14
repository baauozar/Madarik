namespace Madarik.Application.Common.Interfaces;

public interface IHtmlSanitizerService
{
    string Sanitize(string htmlContent);
}
