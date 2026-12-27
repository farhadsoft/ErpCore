namespace ErpCore.Modules.Parties.Domain;

/// <summary>"Retail buyer, &lt;shop&gt;" in the language of the company's country: the name a shop's retail buyer prints with.</summary>
internal static class RetailBuyerName
{
    /// <summary>The length of <c>parties.name</c>; the shop's part is cut so that the whole stays within it.</summary>
    private const int MaxLength = 200;

    public static string For(string country, string shop)
    {
        var prefix = country switch
        {
            "AZ" => "Pərakəndə alıcı",
            "UA" => "Роздрібний покупець",
            "PL" => "Klient detaliczny",
            _ => "Retail buyer",
        } + ", ";

        var room = MaxLength - prefix.Length;
        if (shop.Length > room)
        {
            // Never half of a two-unit character.
            shop = shop[..(char.IsHighSurrogate(shop[room - 1]) ? room - 1 : room)].TrimEnd();
        }

        return prefix + shop;
    }
}
