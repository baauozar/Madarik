namespace Madarik.Application.Features.Courses.DTOs;

/// <summary>The catalogue order. Newest is the default and is never written in a link (the canonical /courses).</summary>
public enum CatalogSort
{
    Newest,
    MostEnrolled,
    Shortest
}

/// <summary>The catalogue price filter. Any is the default and is never written in a link.</summary>
public enum CatalogPrice
{
    Any,
    Free,
    Paid
}

/// <summary>
/// The query-string words for <see cref="CatalogSort"/> ("sort") and <see cref="CatalogPrice"/> ("price"), the only values
/// the catalogue links write and the output cache accepts. An unknown word means the default.
/// </summary>
public static class CatalogOptions
{
    public const string SortKey = "sort";
    public const string PriceKey = "price";

    public static CatalogSort ParseSort(string? value) => value switch
    {
        "popular" => CatalogSort.MostEnrolled,
        "shortest" => CatalogSort.Shortest,
        _ => CatalogSort.Newest
    };

    public static CatalogPrice ParsePrice(string? value) => value switch
    {
        "free" => CatalogPrice.Free,
        "paid" => CatalogPrice.Paid,
        _ => CatalogPrice.Any
    };

    /// <summary>The word a link writes; null for the default (not written).</summary>
    public static string? ToQueryValue(CatalogSort sort) => sort switch
    {
        CatalogSort.MostEnrolled => "popular",
        CatalogSort.Shortest => "shortest",
        _ => null
    };

    /// <summary>The word a link writes; null for the default (not written).</summary>
    public static string? ToQueryValue(CatalogPrice price) => price switch
    {
        CatalogPrice.Free => "free",
        CatalogPrice.Paid => "paid",
        _ => null
    };

    public static bool IsSortValue(string value) => value is "popular" or "shortest";

    public static bool IsPriceValue(string value) => value is "free" or "paid";
}
