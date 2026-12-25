using System.Buffers.Text;
using System.Globalization;
using System.Text;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>
/// The one order of a report by product, on screen, in files and between pages: the name in the order of the Azerbaijani alphabet
/// (Ç after C, Ə after E, Ş after S; digits read as text), then the product id, so equal names still have one order.
/// </summary>
internal sealed class ProductOrder : IComparer<ProductPosition>
{
    public static readonly ProductOrder Instance = new();

    private static readonly CompareInfo Names = CultureInfo.GetCultureInfo("az-Latn-AZ").CompareInfo;

    public int Compare(ProductPosition x, ProductPosition y)
    {
        var byName = Names.Compare(x.Name, y.Name, CompareOptions.None);
        return byName != 0 ? byName : x.ProductId.CompareTo(y.ProductId);
    }
}

/// <summary>Where a product's row stands in the order, and what a page's cursor carries: the last row's name and id.</summary>
internal readonly record struct ProductPosition(string Name, Guid ProductId)
{
    private const int IdLength = 32;

    public static readonly Error CursorInvalid = new("reporting.request_invalid", "The cursor is not one this report gave.");

    public string ToCursor() => Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{ProductId:N}{Name}"));

    public static Result<ProductPosition?> FromCursor(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return Result.Success<ProductPosition?>(null);
        }

        if (!Base64Url.IsValid(cursor))
        {
            return Result.Failure<ProductPosition?>(CursorInvalid);
        }

        var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
        return text.Length >= IdLength && Guid.TryParseExact(text[..IdLength], "N", out var id)
            ? Result.Success<ProductPosition?>(new ProductPosition(text[IdLength..], id))
            : Result.Failure<ProductPosition?>(CursorInvalid);
    }
}
