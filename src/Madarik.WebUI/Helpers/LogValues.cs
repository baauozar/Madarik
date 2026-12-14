namespace Madarik.WebUI.Helpers;

/// <summary>Request values reduced to a fixed set before they reach a log line, so a client cannot forge log text.</summary>
public static class LogValues
{
    /// <summary>The method as one of the known names (any case in, upper case out), or "OTHER".</summary>
    public static string Method(HttpRequest request) => request.Method switch
    {
        var m when HttpMethods.IsGet(m) => HttpMethods.Get,
        var m when HttpMethods.IsHead(m) => HttpMethods.Head,
        var m when HttpMethods.IsPost(m) => HttpMethods.Post,
        var m when HttpMethods.IsPut(m) => HttpMethods.Put,
        var m when HttpMethods.IsPatch(m) => HttpMethods.Patch,
        var m when HttpMethods.IsDelete(m) => HttpMethods.Delete,
        var m when HttpMethods.IsOptions(m) => HttpMethods.Options,
        var m when HttpMethods.IsConnect(m) => HttpMethods.Connect,
        var m when HttpMethods.IsTrace(m) => HttpMethods.Trace,
        _ => "OTHER",
    };
}
