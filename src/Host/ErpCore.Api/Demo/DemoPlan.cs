namespace ErpCore.Api.Demo;

/// <summary>
/// What the demo company trades, in code that does not depend on the locale: the products with their prices and costs, the invoices of
/// the last weeks, who paid and when. Dates are offsets from the seed day, because the demo is re-seeded nightly and an invoice dated
/// last December would age out of every report. Names come from <see cref="DemoProfile"/>; everything else here is shared, so the
/// expected amounts the seed checks follow from this table and the profile's VAT rate alone.
/// <para>No interest of any kind: the late invoices are simply overdue, and a payment pays exactly what it says.</para>
/// </summary>
internal static class DemoPlan
{
    /// <summary>The invoice and order codes: the first three are the seed's original products, the rest are new.</summary>
    public const string Widget = "WIDGET";
    public const string Gadget = "GADGET";
    public const string Sample = "ACCESSORY";
    public const string Cable = "CABLE";
    public const string Bracket = "BRACKET";
    public const string Adapter = "ADAPTER";
    public const string Kit = "KIT";
    public const string Consulting = "CONSULT";

    /// <summary>The products in the order the profile names them: Widget, Gadget, Sample, then the four more goods, then the service.</summary>
    public static IReadOnlyList<DemoProduct> Products { get; } =
    [
        new(Widget, "goods", "C62", 20.00m, 10.00m, 1000m),
        new(Gadget, "goods", "C62", 40.00m, 25.00m, 500m),
        new(Sample, "goods", "C62", 5.00m, 0m, 200m),
        new(Cable, "goods", "MTR", 12.00m, 6.00m, 800m),
        new(Bracket, "goods", "C62", 8.00m, 3.00m, 600m),
        new(Adapter, "goods", "C62", 30.00m, 15.00m, 300m),
        new(Kit, "goods", "SET", 150.00m, 90.00m, 40m),
        new(Consulting, "service", "HUR", 90.00m, 0m, 0m),
    ];

    /// <summary>Customers by index: 0 and 1 are the profile's two, 2 to 5 its four more.</summary>
    public const int CustomerCount = 6;

    /// <summary>
    /// Fourteen posted invoices over the last 75 days, oldest first, so the document numbers run in date order. Terms and payments
    /// are chosen so that the ageing report has an invoice in every bucket (not due, 1-30, 31-60 and 61-90 days overdue), the
    /// receivables screen has paid, part-paid and open ones, and the sales report has three months of bars.
    /// </summary>
    public static IReadOnlyList<DemoInvoice> Invoices { get; } =
    [
        // Overdue 68 days: the 61-90 bucket.
        new(75, 0, [new(Widget, 10), new(Cable, 20)], 7, 0, 0),
        // Overdue 44 days, half paid, and the credit note below is against it: the 31-60 bucket.
        new(58, 1, [new(Gadget, 3), new(Sample, 4)], 14, 50, 20),
        // Overdue 22 days.
        new(52, 2, [new(Kit, 2)], 30, 0, 0),
        new(47, 3, [new(Consulting, 8), new(Adapter, 5)], 14, 100, 10),
        new(44, 0, [new(Widget, 25), new(Bracket, 40)], 14, 100, 12),
        new(39, 4, [new(Gadget, 5), new(Cable, 30)], 14, 100, 9),
        new(33, 1, [new(Kit, 1), new(Adapter, 4), new(Consulting, 3)], 14, 100, 20),
        // Overdue 14 days.
        new(28, 5, [new(Widget, 12), new(Sample, 10)], 14, 0, 0),
        new(24, 2, [new(Gadget, 4), new(Bracket, 20)], 14, 100, 7),
        // Overdue 5 days, 60% paid.
        new(19, 3, [new(Consulting, 12)], 14, 60, 10),
        // Not yet due.
        new(14, 0, [new(Widget, 15), new(Cable, 25), new(Adapter, 6)], 30, 0, 0),
        new(9, 4, [new(Gadget, 6), new(Kit, 1)], 30, 100, 3),
        new(5, 5, [new(Cable, 40), new(Bracket, 30), new(Sample, 6)], 14, 0, 0),
        new(2, 1, [new(Adapter, 10), new(Consulting, 5)], 14, 0, 0),
    ];

    /// <summary>The credit note: one Gadget of the second invoice, credited on the day it is made out.</summary>
    public static DemoCreditNote CreditNote { get; } = new(1, Gadget, 1, 30);

    /// <summary>Stock moved to the second warehouse after the receipts, so that it is not empty.</summary>
    public static IReadOnlyList<DemoLine> Transfer { get; } = [new(Widget, 20), new(Gadget, 10), new(Kit, 5)];

    /// <summary>Two draft customer orders, waiting to be invoiced: (days ago, customer, lines).</summary>
    public static IReadOnlyList<DemoInvoice> Orders { get; } =
    [
        new(3, 2, [new(Widget, 30), new(Bracket, 50)], 0, 0, 0),
        new(1, 5, [new(Gadget, 8), new(Consulting, 4)], 0, 0, 0),
    ];

    /// <summary>The retail price list sells at each product's price; the wholesale one takes ten per cent off, rounded to the cent.</summary>
    public const int WholesaleDiscountPercent = 10;
}

/// <summary>A product the demo trades: what it is, what it sells and costs, and how much of it is received into the main warehouse.</summary>
internal sealed record DemoProduct(string Code, string Kind, string Unit, decimal Price, decimal Cost, decimal Stock)
{
    public bool IsGoods => Kind == "goods";
}

/// <summary>A line of a demo document: a product code and a whole quantity.</summary>
internal sealed record DemoLine(string Product, int Quantity);

/// <summary>
/// A demo invoice: issued <paramref name="DaysAgo"/> days before the seed day to customer number <paramref name="Customer"/>, due
/// <paramref name="DueDays"/> days after issue, and paid <paramref name="PaidPercent"/> per cent of its total <paramref name="PayAfterDays"/>
/// days after issue. An order uses only the first three.
/// </summary>
internal sealed record DemoInvoice(int DaysAgo, int Customer, IReadOnlyList<DemoLine> Lines, int DueDays, int PaidPercent, int PayAfterDays);

/// <summary>A credit note against invoice number <paramref name="Invoice"/> of <see cref="DemoPlan.Invoices"/>, made out <paramref name="DaysAgo"/> days ago.</summary>
internal sealed record DemoCreditNote(int Invoice, string Product, int Quantity, int DaysAgo);
