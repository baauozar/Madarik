namespace Madarik.Application.Common.Exceptions;

public sealed class NotFoundException : Exception
{
    public NotFoundException(string resourceName, object key)
        : base($"Resource '{resourceName}' ({key}) was not found.")
    {
    }
}
