using System.Text;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Tests;

/// <summary>What an opening stock file says, row by row, before any stock is looked at, and what a load does with each row.</summary>
public sealed class OpeningFileTests
{
    private const string Header = "warehouse,code,quantity,unitCost";

    private static readonly OpeningWarehouse Main = new(Guid.CreateVersion7(), "MAIN", "Main", IsActive: true);

    private static readonly ProductInfo Goods = Product("P-1");

    [Theory]
    [InlineData("Warehouse,Code,Quantity,Unit cost (excl. VAT),Name")]
    [InlineData("Anbar,Kod,Miqdar,Maya dəyəri (ƏDV-siz),Ad")]
    [InlineData("Склад,Код,Кількість,Собівартість (без ПДВ),Назва")]
    [InlineData("Magazyn,Kod,Ilość,Koszt jednostkowy (bez VAT),Nazwa")]
    // The template of a company that pays no VAT (decision 195).
    [InlineData("Warehouse,Code,Quantity,Unit price (what you paid),Name")]
    [InlineData("Anbar,Kod,Miqdar,Vahidin qiyməti (ödədiyiniz),Ad")]
    [InlineData("Склад,Код,Кількість,Ціна за одиницю (яку ви сплатили),Назва")]
    [InlineData("Magazyn,Kod,Ilość,Cena jednostkowa (zapłacona),Nazwa")]
    // What other programs call the columns (ERPCO-957).
    [InlineData("Anbar kodu,Malın kodu,Qalıq,Maya dəyəri (ƏDV-siz),Malın adı")]
    [InlineData("Код склада,Код товара,Остаток,unitCost,Наименование")]
    [InlineData("Склад,Код,Остаток,Себестоимость,Наименование")]
    public void A_header_is_read_in_every_interface_language(string header)
    {
        var row = Assert.Single(Rows($"{header}\nMAIN,P-1,5,\"10,5\",Cable"));

        Assert.Empty(row.Errors);
        Assert.Equal((5m, 10.5m, 52.5m), (row.Quantity, row.UnitCost, row.TotalCost));
    }

    [Theory]
    [InlineData("en", "Series")]
    [InlineData("az", "Seriya")]
    [InlineData("uk", "Серія")]
    [InlineData("pl", "Seria")]
    public void The_template_calls_the_column_series_and_the_file_is_read_by_that_name(string language, string header)
    {
        Assert.Equal(header, OpeningFileReader.Columns.Single(column => column.Name == OpeningFileReader.Characteristic).Label(language));
        Assert.Equal("Ag", Assert.Single(Rows($"warehouse,code,{header},quantity,unitCost\nMAIN,P-1,Ag,5,10")).CharacteristicText);
    }

    [Theory]
    [InlineData("Characteristic")]
    [InlineData("Характеристика")]
    [InlineData("Cecha")]
    // What other programs call it (ERPCO-1107).
    [InlineData("Партия")]
    [InlineData("Серия")]
    public void A_series_column_of_an_earlier_template_or_another_program_is_read(string header) =>
        Assert.Equal("Ag", Assert.Single(Rows($"warehouse,code,{header},quantity,unitCost\nMAIN,P-1,Ag,5,10")).CharacteristicText);

    /// <summary>A code is only looked up, so digits will do; a series is stored as it is written, so a number is refused there.</summary>
    [Theory]
    [InlineData(0, "7", null)]
    [InlineData(1, "7", null)]
    [InlineData(2, "7", "characteristic")]
    [InlineData(0, "7.5", "warehouse")]
    [InlineData(1, "7.5", "code")]
    public void A_whole_number_is_taken_for_a_code_and_not_for_a_series(int column, string number, string? refused)
    {
        var cells = Cells("MAIN,P-1,Ag,5,10");
        cells[column] = new ImportCell(ImportCellKind.Number, number);

        var row = Assert.Single(OpeningFileReader.Read(new ImportSheet(Cells("warehouse,code,characteristic,quantity,unitCost"), [new ImportRow(2, cells)])).Value);

        Assert.Equal(refused, row.Errors.SingleOrDefault()?.Field);
        if (refused is null)
        {
            Assert.Equal(number, column == 0 ? row.WarehouseCode : row.ProductCode);
        }
    }

    /// <summary>A file of a person's own may have the unit beside the name; neither is read.</summary>
    [Theory]
    [InlineData("Vahid")]
    [InlineData("Ölçü vahidi")]
    [InlineData("Од. вим.")]
    [InlineData("J.m.")]
    public void A_column_with_the_unit_is_taken_and_not_read(string header)
    {
        var row = Assert.Single(Rows($"{Header},{header}\nMAIN,P-1,5,10,whatever"));

        Assert.Empty(row.Errors);
        Assert.Equal((5m, 10m), (row.Quantity, row.UnitCost));
    }

    /// <summary>What the filled template says is what the load reads: a code letter by letter, a cost in every language.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("az")]
    [InlineData("uk")]
    [InlineData("pl")]
    public void A_filled_template_is_read_back_as_it_was_written(string language)
    {
        string[] codes = ["007", "'7", "=1+1", "12-05", "1,5", "+994"];
        var file = OpeningStockTemplate.Write(
            new Currency("AZN"),
            language,
            characteristics: true,
            vatPayer: true,
            new OpeningGoods("'01", 1, 1, [.. codes.Select(code => new OpeningGoodsRow(code, "=SUM(1)", "XYZ", 1234.5678m)), new("ZERO", "Cable", "KGM", 0m)]));

        var rows = OpeningFileReader.Read(ImportFileReader.ReadXlsx(file.Content, OpeningFileReader.Limits).Value).Value;

        Assert.All(rows, row => Assert.Empty(row.Errors));
        Assert.Equal([.. codes, "ZERO"], rows.Select(row => row.ProductCode));
        Assert.All(rows, row => Assert.Equal("'01", row.WarehouseCode));
        Assert.All(rows, row => Assert.Equal(0m, row.Quantity));
        Assert.Equal([.. codes.Select(_ => 1234.5678m), 0m], rows.Select(row => row.UnitCost));
        // A cost of nothing is left to type, not written.
        Assert.Null(rows[^1].TypedUnitCost);
    }

    [Theory]
    [InlineData("en", "Box", "Pack", "Roll")]
    [InlineData("az", "Qutu", "Paket", "Rulon")]
    [InlineData("uk", "Коробка", "Упаковка", "Рулон")]
    [InlineData("pl", "Pudełko", "Opakowanie", "Rolka")]
    public void The_template_calls_a_box_a_pack_and_a_roll_as_the_product_form_does(string language, string box, string pack, string roll)
    {
        var words = OpeningTemplateWords.For(language);

        Assert.Equal((box, pack, roll, "XYZ"), (words.UnitName("XBX"), words.UnitName("XPK"), words.UnitName("XRO"), words.UnitName("XYZ")));
    }

    [Fact]
    public void Every_wrong_header_is_named_at_once()
    {
        var refused = Read("warehouse,code,code,stock,unitCost\nMAIN,P-1,1,1,1");

        Assert.Equal("metadata.import_header_invalid", refused.Error!.Code);
        var columns = Assert.IsAssignableFrom<IEnumerable<ImportHeaderProblem>>(refused.Error.Extensions!["columns"]);
        Assert.Equal(["code repeated", "stock unknown", "quantity missing"], columns.Select(column => $"{column.Header ?? column.Field} {column.Problem}"));
    }

    /// <summary>A price of another program may hold VAT, so it is not taken for the cost.</summary>
    [Fact]
    public void A_purchase_price_is_not_taken_for_the_cost()
    {
        var refused = Read("Anbar,Kod,Qalıq,Alış qiyməti\nMAIN,P-1,1,1");

        var columns = Assert.IsAssignableFrom<IEnumerable<ImportHeaderProblem>>(refused.Error!.Extensions!["columns"]);
        Assert.Equal(["Alış qiyməti unknown", "unitCost missing"], columns.Select(column => $"{column.Header ?? column.Field} {column.Problem}"));
    }

    [Theory]
    [InlineData("1", "001,00001,000001")]
    [InlineData("1234567890123", "01234567890123")]
    [InlineData("2", null)]
    [InlineData("12345678901234", null)]
    [InlineData("01", null)]
    [InlineData("1a", null)]
    [InlineData("", null)]
    public void A_code_that_may_have_lost_its_zeros_names_the_codes_it_may_be(string code, string? meant)
    {
        string[] company = ["001", "00001", "000001", "0000001", "01234567890123", "012345678901234", "000000000000002", "01a"];

        var found = ImportLostZeros.Meant(code, company.Contains);

        Assert.Equal(meant, found is null ? null : string.Join(',', found));
    }

    [Theory]
    [InlineData(",P-1,1,1", "inventory.opening_row_required")]
    [InlineData("MAIN,,1,1", "inventory.opening_row_required")]
    [InlineData("OTHER,P-1,1,1", "inventory.opening_row_warehouse")]
    [InlineData("CLOSED,P-1,1,1", "inventory.opening_row_warehouse")]
    [InlineData("MAIN,main,1,1", "inventory.opening_row_product")]
    [InlineData("MAIN,OLD,1,1", "inventory.opening_row_product")]
    [InlineData("MAIN,WORK,1,1", "inventory.opening_row_service")]
    [InlineData("MAIN,P-1,five,1", "inventory.opening_row_number")]
    [InlineData("MAIN,P-1,-1,1", "inventory.opening_row_negative")]
    [InlineData("MAIN,P-1,1,-0.00001", "inventory.opening_row_negative")]
    [InlineData("MAIN,P-1,100000000000000,1", "inventory.opening_row_range")]
    [InlineData("MAIN,P-1,0.00001,1", "inventory.opening_row_range")]
    [InlineData("MAIN,P-1,99999999999999,99999999999999", "inventory.opening_row_range")]
    [InlineData("MAIN,P-1,1,1,x", "metadata.import_cell_without_header")]
    public void A_row_that_cannot_be_loaded_says_why(string row, string code) =>
        Assert.Equal(code, Assert.Single(Assert.Single(Rows($"{Header}\n{row}")).Errors).Code);

    [Theory]
    [InlineData("OTHER,P-1,1,1", "OTHER", "OTHER")]
    [InlineData("MAIN,WORK,1,1", "WORK", "WORK")]
    [InlineData("MAIN,P-1,five,1", "five", "five")]
    [InlineData("MAIN,P-1,1,ten", "ten", null)]
    [InlineData("MAIN,P-1,1,1,x", "x", null)]
    [InlineData(",P-1,1,1", null, null)]
    public void A_row_error_says_what_the_cell_holds_and_no_cost_to_a_caller_without_the_right(string row, string? typed, string? withoutCost)
    {
        var error = Assert.Single(Assert.Single(Rows($"{Header}\n{row}")).Errors);

        Assert.Equal((typed, withoutCost), (error.Typed, error.WithoutCost().Typed));
    }

    /// <summary>"1.250" is a thousand to one file and a fraction to another, so a cost written so is not guessed (decision 217).</summary>
    [Theory]
    [InlineData("MAIN,P-1,5,1.250", "1.250")]
    [InlineData("MAIN,P-1,5,\"1,250\"", "1,250")]
    public void A_cost_with_one_mark_and_three_digits_is_refused_with_both_readings(string row, string typed)
    {
        var error = Assert.Single(Assert.Single(Rows($"{Header}\n{row}")).Errors);

        Assert.Equal(("inventory.opening_row_amount_mark", "unitCost", typed), (error.Code, error.Field, error.Typed));
        Assert.Equal(["1250", "1.25"], error.Meant);
        var hidden = error.WithoutCost();
        Assert.Equal((null, null), (hidden.Typed, hidden.Meant));
    }

    /// <summary>The rule is money's: a quantity of one and a quarter is written "1.250", and a number cell says what it holds.</summary>
    [Fact]
    public void Three_digits_are_taken_for_a_quantity_and_from_a_number_cell()
    {
        var quantity = Assert.Single(Rows($"{Header}\nMAIN,P-1,1.250,4"));
        var cells = Cells("MAIN,P-1,5,0");
        cells[3] = new ImportCell(ImportCellKind.Number, "1.250");
        var number = Assert.Single(OpeningFileReader.Read(new ImportSheet(Cells(Header), [new ImportRow(2, cells)])).Value);

        Assert.Empty(quantity.Errors);
        Assert.Equal(1.25m, quantity.Quantity);
        Assert.Empty(number.Errors);
        Assert.Equal(1.25m, number.UnitCost);
    }

    /// <summary>The template writes a cost as text, so a cost of three decimals must not come back as one that is refused.</summary>
    [Fact]
    public void A_cost_of_three_decimals_in_the_template_is_read_back()
    {
        var file = OpeningStockTemplate.Write(
            new Currency("AZN"),
            "en",
            characteristics: false,
            vatPayer: true,
            new OpeningGoods("MAIN", 1, 1, [new OpeningGoodsRow("A", "Cable", "KGM", 1.255m), new("B", "Cable", "KGM", 1.25m)]));

        var rows = OpeningFileReader.Read(ImportFileReader.ReadXlsx(file.Content, OpeningFileReader.Limits).Value).Value;

        Assert.All(rows, row => Assert.Empty(row.Errors));
        Assert.Equal([1.255m, 1.25m], rows.Select(row => row.UnitCost));
    }

    [Fact]
    public void A_cost_of_zero_is_sent_back_only_with_the_right()
    {
        var error = Assert.Single(Checked("5,0", OpeningBook.Nothing).Errors);

        Assert.Equal(("0", null), (error.Typed, error.WithoutCost().Typed));
    }

    [Fact]
    public void A_long_cell_is_cut_and_a_control_character_becomes_a_space()
    {
        Assert.Equal(new string('a', 50) + "…", ImportCellRules.Typed(new string('a', 51)));

        // A pair is not cut in two.
        Assert.Equal(new string('a', 49) + "…", ImportCellRules.Typed(new string('a', 49) + "\U0001F600"));
        Assert.Equal("a b", ImportCellRules.Typed("a\tb"));
        Assert.Null(ImportCellRules.Typed(""));
    }

    [Fact]
    public void A_product_twice_in_a_warehouse_is_wrong_in_every_row_that_has_it()
    {
        var rows = Rows($"{Header}\nMAIN,P-1,1,1\nMAIN,P-2,1,1\nMAIN,P-1,2,1");

        Assert.Equal([1, 0, 1], rows.Select(row => row.Errors.Count));
        Assert.Equal([2, 4], rows[0].Errors[0].Rows!);
        Assert.Equal("metadata.import_duplicate_row", rows[2].Errors[0].Code);
    }

    [Fact]
    public void Figures_are_rounded_to_four_decimals_and_the_row_says_so()
    {
        var rows = Rows($"{Header}\nMAIN,P-1,1.00005,2\nMAIN,P-2,1.0001,2.00000");

        Assert.Equal((1.0001m, true), (rows[0].Quantity, rows[0].IsRounded));
        Assert.Equal((1.0001m, false), (rows[1].Quantity, rows[1].IsRounded));
    }

    /// <summary>The rule for a row by what the book holds of its product and what the file says; the first rule that fits wins.</summary>
    [Theory]
    [InlineData("nothing", "5,10", "new", null)]
    [InlineData("nothing", "0,10", "empty", null)]
    [InlineData("nothing", ",", "empty", null)]
    [InlineData("nothing", "5,0", "invalid", "inventory.opening_row_cost")]
    [InlineData("nothing", "5,0.00001", "invalid", "inventory.opening_row_cost")]
    [InlineData("holds 3", "5,10", "new", null)]
    [InlineData("holds 3", "5,0", "invalid", "inventory.opening_row_cost")]
    [InlineData("holds 5", "5,10", "existing", null)]
    [InlineData("holds 5", "5,0", "existing", null)]
    [InlineData("holds 5", "4,10", "more", null)]
    [InlineData("holds 5", "0,0", "more", null)]
    [InlineData("holds 5, sold 6 since", "4,10", "more", null)]
    [InlineData("holds 3, sold 4 since", "5,10", "below_zero", null)]
    [InlineData("holds 3, sold 4 since", "3,10", "below_zero", null)]
    [InlineData("short of 1", "5,10", "below_zero", null)]
    [InlineData("short of 1", "0,0", "below_zero", null)]
    [InlineData("counted", "5,10", "counted", null)]
    [InlineData("counted", "3,10", "existing", null)]
    [InlineData("counted and opened later", "5,10", "counted", null)]
    [InlineData("opened later", "5,10", "later_opening", null)]
    [InlineData("opened later", "3,10", "existing", null)]
    [InlineData("holds 3 without cost", "5,10", "no_cost", null)]
    [InlineData("holds 3 without cost", "5,0", "no_cost", null)]
    [InlineData("on the way", "5,10", "not_received", null)]
    [InlineData("on the way", "0,0", "not_received", null)]
    [InlineData("on the way, holds 9", "5,10", "not_received", null)]
    public void What_a_load_does_with_a_row(string stock, string figures, string outcome, string? code)
    {
        var book = stock switch
        {
            "holds 3" => Held(3m, 30m),
            "holds 5" => Held(5m, 50m),
            "holds 5, sold 6 since" => Held(5m, 50m) with { MovedSince = -6m },
            "holds 3, sold 4 since" => Held(3m, 30m) with { MovedSince = -4m },
            "short of 1" => Held(-1m, -10m),
            "counted" => Held(3m, 30m) with { IsCounted = true },
            "counted and opened later" => Held(3m, 30m) with { IsCounted = true, HasLaterOpening = true },
            "opened later" => Held(3m, 30m) with { HasLaterOpening = true },
            "holds 3 without cost" => Held(3m, 0m),
            "on the way" => OpeningBook.Nothing with { IsNotReceived = true },
            "on the way, holds 9" => Held(9m, 90m) with { IsNotReceived = true },
            _ => OpeningBook.Nothing,
        };

        var row = Checked(figures, book);

        Assert.Equal((outcome, code), (row.Outcome, row.Errors.SingleOrDefault()?.Code));
    }

    /// <summary>Every fault of a row is said at once (decision 174): a missing cost does not wait until the rest is put right.</summary>
    [Theory]
    [InlineData("MAIN,NONE,5,0", "inventory.opening_row_product|inventory.opening_row_cost")]
    [InlineData("NONE,P-1,5,", "inventory.opening_row_warehouse|inventory.opening_row_cost")]
    [InlineData("NONE,NONE,5,", "inventory.opening_row_warehouse|inventory.opening_row_product|inventory.opening_row_cost")]
    [InlineData("MAIN,P-2,abc,", "inventory.opening_row_number|inventory.opening_row_cost")]
    [InlineData("MAIN,NONE,5,abc", "inventory.opening_row_number|inventory.opening_row_product")]
    [InlineData("MAIN,NONE,0,0", "inventory.opening_row_product")]
    [InlineData("MAIN,NONE,5,10", "inventory.opening_row_product")]
    [InlineData("MAIN,WORK,5,0", "inventory.opening_row_service")]
    [InlineData("NONE,P-1,99999999999999,99999999999999", "inventory.opening_row_range|inventory.opening_row_warehouse")]
    public void A_wrong_row_says_every_fault_at_once(string line, string codes)
    {
        var row = Assert.Single(OpeningFileCheck.Run(Rows($"{Header}\n{line}"), NoBooks));

        Assert.Equal((OpeningOutcomes.Invalid, codes), (row.Outcome, string.Join('|', row.Errors.Select(error => error.Code))));
    }

    /// <summary>What the book holds already needs no cost, so a row that is wrong otherwise is not told to have one.</summary>
    [Theory]
    [InlineData("5", "metadata.import_duplicate_row")]
    [InlineData("6", "metadata.import_duplicate_row|inventory.opening_row_cost")]
    [InlineData("abc", "inventory.opening_row_number|metadata.import_duplicate_row")]
    public void A_wrong_row_needs_a_cost_only_for_pieces_the_book_does_not_hold(string quantity, string codes)
    {
        var rows = OpeningFileCheck.Run(
            Rows($"{Header}\nMAIN,P-1,{quantity},\nMAIN,P-1,5,10"),
            new OpeningStockState(new Dictionary<(Guid, Guid, Guid?), OpeningBook> { [(Main.Id, Goods.Id, null)] = Held(5m, 50m) }));

        Assert.Equal(codes, string.Join('|', rows[0].Errors.Select(error => error.Code)));
    }

    /// <summary>
    /// The book holds 10 pieces of another series. A row that names no series it can read may be about a new one, so its missing cost is
    /// said at once; of a product that was counted no series is booked, and a row of nothing adds nothing.
    /// </summary>
    [Theory]
    [InlineData(",3,", false, "inventory.opening_row_characteristic_required|inventory.opening_row_cost")]
    [InlineData(",10,", false, "inventory.opening_row_characteristic_required|inventory.opening_row_cost")]
    [InlineData("BAD,3,", false, "inventory.characteristic_invalid|inventory.opening_row_cost")]
    [InlineData(",abc,", false, "inventory.opening_row_number|inventory.opening_row_characteristic_required|inventory.opening_row_cost")]
    [InlineData(",3,10", false, "inventory.opening_row_characteristic_required")]
    [InlineData(",3,", true, "inventory.opening_row_characteristic_required")]
    [InlineData("BAD,0,", false, "inventory.characteristic_invalid")]
    public void A_row_without_a_series_that_can_be_read_says_its_missing_cost_too(string cells, bool isCounted, string codes)
    {
        var values = new OpeningValues(
            InUse: true,
            new HashSet<Guid> { Goods.Id },
            new Dictionary<(Guid Product, string Text), Result<CharacteristicMatch>>
            {
                [(Goods.Id, "BAD")] = Result.Failure<CharacteristicMatch>(new Error("inventory.characteristic_invalid", "Not a name.")),
            });
        var book = Held(10m, 100m) with { IsCounted = isCounted };

        var row = Assert.Single(OpeningFileCheck.Run(
            Rows($"warehouse,code,characteristic,quantity,unitCost\nMAIN,P-1,{cells}", values),
            new OpeningStockState(new Dictionary<(Guid, Guid, Guid?), OpeningBook> { [(Main.Id, Goods.Id, null)] = book })));

        Assert.Equal((OpeningOutcomes.Invalid, codes), (row.Outcome, string.Join('|', row.Errors.Select(error => error.Code))));
    }

    /// <summary>Pieces without a series, held or on their way, stop every series of the product, a new one too.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_book_of_a_new_series_keeps_what_pieces_without_one_say(bool holds, bool expects)
    {
        var book = (Held(10m, 100m) with { HoldsWithoutValue = holds, ExpectsWithoutValue = expects }).OfNewValue();

        Assert.Equal((0m, holds, expects), (book.Quantity, book.HasNoValue, book.IsNotReceived));
    }

    [Fact]
    public void A_series_in_a_company_without_them_is_said_beside_an_unknown_code()
    {
        var row = Assert.Single(OpeningFileCheck.Run(Rows($"{Header},characteristic\nMAIN,NONE,5,,L-1"), NoBooks));

        Assert.Equal(
            ["inventory.opening_row_characteristic_off", "inventory.opening_row_product", "inventory.opening_row_cost"],
            row.Errors.Select(error => error.Code));
    }

    private static OpeningStockState NoBooks => new(new Dictionary<(Guid, Guid, Guid?), OpeningBook>());

    [Fact]
    public void Only_what_the_file_has_more_than_the_book_is_added()
    {
        var added = Checked("5,12", Held(3m, 30m));
        var loaded = Checked("3,12", Held(3m, 30m));

        Assert.Equal((2m, 24m), (added.Added, added.AddedCost));
        Assert.Equal((0m, 0m), (loaded.Added, loaded.AddedCost));
    }

    /// <summary>An existing row says when the cost is another one: the opening's, or else the book's average.</summary>
    [Theory]
    [InlineData("opening", "5,10", false)]
    [InlineData("opening", "5,11", true)]
    [InlineData("average", "3,10", false)]
    [InlineData("average", "3,11", true)]
    public void An_existing_row_says_that_its_cost_differs(string from, string figures, bool differs)
    {
        var opening = new LiveOpening(Guid.CreateVersion7(), "IQ/2026/0001", new DateOnly(2026, 1, 1), 10m);
        var book = from == "opening" ? Held(5m, 55m) with { Opening = opening } : Held(3m, 30m);

        var row = Checked(figures, book);

        Assert.Equal(("existing", differs), (row.Outcome, row.CostDiffers));
        Assert.Equal(from == "opening" ? opening : null, row.Existing);
    }

    /// <summary>Only a row that will be added says which opening is there already.</summary>
    [Fact]
    public void A_row_added_on_top_of_an_opening_names_it()
    {
        var opening = new LiveOpening(Guid.CreateVersion7(), "IQ/2026/0001", new DateOnly(2026, 1, 1), 10m);
        var book = Held(3m, 30m) with { Opening = opening };

        Assert.Equal(opening, Checked("5,10", book).PriorOpening);
        Assert.Null(Checked("3,10", book).PriorOpening);
        Assert.Null(Checked("2,10", book).PriorOpening);
        Assert.Null(Checked("5,10", Held(3m, 30m)).PriorOpening);
    }

    private static OpeningCheckedRow Checked(string figures, OpeningBook book) =>
        Assert.Single(OpeningFileCheck.Run(
            Rows($"{Header}\nMAIN,P-1,{figures}"),
            new OpeningStockState(new Dictionary<(Guid, Guid, Guid?), OpeningBook> { [(Main.Id, Goods.Id, null)] = book })));

    /// <summary>The stock file of another program has no warehouse and more columns than the load takes (ERPCO-960).</summary>
    [Fact]
    public void A_file_without_a_warehouse_is_about_the_one_that_was_named()
    {
        var row = Assert.Single(Read("Kod,Barkod,Say,Alış\nP-1,99,5,10\n", "2:-,4:unitCost", "MAIN").Value);

        Assert.Empty(row.Errors);
        Assert.Equal(("MAIN", "P-1", 5m, 10m), (row.WarehouseCode, row.ProductCode, row.Quantity, row.UnitCost));
    }

    [Fact]
    public void A_warehouse_column_says_it_row_by_row_and_an_empty_one_is_not_filled_in()
    {
        var rows = Read("warehouse,code,quantity,unitCost\nSHOP,P-1,5,10\n,P-1,5,10\n", null, "MAIN").Value;

        Assert.Equal(["SHOP", null], rows.Select(row => row.WarehouseCode));
    }

    [Fact]
    public void Without_a_warehouse_the_column_is_still_missing()
    {
        var refused = Read("Kod,Say,Alış\nP-1,5,10\n", "3:unitCost", null);

        var column = Assert.Single((IReadOnlyList<ImportHeaderProblem>)refused.Error!.Extensions!["columns"]!);
        Assert.Equal(("warehouse", "missing"), (column.Field, column.Problem));
    }

    /// <summary>The stock report of another program: a title, an empty row, the names, the goods and their total (ERPCO-995).</summary>
    [Fact]
    public void A_title_and_a_total_row_are_not_read_as_stock()
    {
        var choice = ImportChoice.Parse("3:unitCost", null).Value;
        var sheet = ImportFileReader.ReadTable(
            Encoding.UTF8.GetBytes("Qalıq hesabatı\n\nKod,Qalıq,Alış\nP-1,5,10\nCəmi,5,\n"),
            isCsv: true,
            OpeningFileReader.Limits,
            choice,
            OpeningFileReader.IsColumn).Value;

        var table = OpeningFileReader.WithoutTotals(sheet, choice);

        Assert.Equal(3, table.HeaderRow);
        Assert.Equal([new ImportTotalRow(5, "Cəmi")], table.LeftOut);
        var row = Assert.Single(OpeningFileReader.Read(table, choice, "MAIN").Value);
        Assert.Equal((4, "P-1", 5m, 10m), (row.Number, row.ProductCode, row.Quantity, row.UnitCost));
        Assert.Empty(row.Errors);
    }

    /// <summary>What a look proposes is not what a check reads: see A_purchase_price_is_not_taken_for_the_cost (ERPCO-996).</summary>
    [Fact]
    public void An_article_and_a_purchase_price_are_suggested_for_the_code_and_the_cost()
    {
        var sheet = ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes("Artikul,Qalıq,Alış qiyməti,Satış qiyməti\nP-1,5,10,15\n"), OpeningFileReader.Limits).Value;

        var matches = OpeningFileReader.Suggest(OpeningFileReader.Match(sheet, ImportChoice.None), ImportChoice.None);

        Assert.Equal(["code suggested", "quantity ", "unitCost suggested", " unknown"], matches.Select(match => $"{match.Field} {match.Problem}"));
    }

    /// <summary>One warehouse for every row (ERPCO-994) is said of this file; the next one may hold the stock of two (ERPCO-996).</summary>
    [Theory]
    [InlineData("Anbar", false)]
    [InlineData("Filial", true)]
    public void A_warehouse_column_that_is_left_out_is_not_remembered(string header, bool isRemembered)
    {
        var sheet = ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes($"{header},Kod,Qeyd\nDepo,P-1,x\n"), OpeningFileReader.Limits).Value;
        var memory = isRemembered ? new ImportMemory([new ImportRemembered(string.Empty, ImportRemembered.MarkOf(header), "warehouse")]) : ImportMemory.Empty;

        var kept = OpeningFileReader.New(memory, sheet, ImportChoice.Parse("1:-,3:-", null).Value, seesCost: true, keepsSeries: true);

        Assert.Equal([$"{ImportRemembered.MarkOf("qeyd")} -"], kept.Select(choice => $"{choice.Mark} {choice.Value}"));
    }

    /// <summary>
    /// While series are off a series column can only be left out (ERPCO-1098). Kept, that would drop the batches of the next file after
    /// series are switched on; a column whose header says it is something else was left out on purpose.
    /// </summary>
    [Theory]
    [InlineData("Lot", false, false)]
    [InlineData("Партия", false, false)]
    [InlineData("Seriya", false, false)]
    [InlineData("Lot", true, true)]
    [InlineData("Партия", true, true)]
    [InlineData("Seriya", true, true)]
    [InlineData("Ad", false, true)]
    public void A_column_left_out_while_series_are_off_is_not_remembered(string header, bool keepsSeries, bool isRemembered)
    {
        var sheet = ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes($"Anbar,Kod,Qalıq,{header}\nDepo,P-1,5,x\n"), OpeningFileReader.Limits).Value;

        var kept = OpeningFileReader.New(ImportMemory.Empty, sheet, ImportChoice.Parse("4:-", null).Value, seesCost: true, keepsSeries);

        Assert.Equal(
            isRemembered ? [$"{ImportRemembered.MarkOf(header)} -"] : [],
            kept.Select(choice => $"{choice.Mark} {choice.Value}"));
    }

    /// <summary>Who may not see costs settles their own file, not what the cost column is for everybody after them (ERPCO-996).</summary>
    [Theory]
    [InlineData("Alış", true, "4:-", "")]
    [InlineData("Alış", true, "4:characteristic", "")]
    [InlineData("Alış", false, "4:-", "")]
    [InlineData("Maya dəyəri (ƏDV-siz)", false, "4:-", "")]
    [InlineData("Maya dəyəri (ƏDV-siz)", false, "4:characteristic", "")]
    [InlineData("Alış", false, "4:characteristic", "")]
    [InlineData("Alış", false, "2:unitCost,4:characteristic", "")]
    [InlineData("Alış", false, "2:-,4:-", "")]
    [InlineData("Alış", true, "2:code,4:-", "Xkod code")]
    public void A_caller_without_the_cost_right_does_not_change_the_cost_column(string header, bool isRemembered, string said, string expected)
    {
        var sheet = ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes($"Anbar,Xkod,Qalıq,{header}\nDepo,P-1,5,10\n"), OpeningFileReader.Limits).Value;
        var memory = isRemembered ? new ImportMemory([new ImportRemembered(string.Empty, ImportRemembered.MarkOf(header), "unitCost")]) : ImportMemory.Empty;
        var choice = ImportChoice.Parse(said, null).Value;

        Assert.Equal(
            expected.Length == 0 ? "" : $"{ImportRemembered.MarkOf(expected.Split(' ')[0])} {expected.Split(' ')[1]}",
            string.Join(' ', OpeningFileReader.New(memory, sheet, choice, seesCost: false, keepsSeries: true).Select(kept => $"{kept.Mark} {kept.Value}")));
        Assert.Contains(OpeningFileReader.New(memory, sheet, choice, seesCost: true, keepsSeries: true), kept => kept.Mark == ImportRemembered.MarkOf(header));
    }

    /// <summary>A file that also has a column named as the cost does not open the remembered one to them.</summary>
    [Fact]
    public void A_remembered_cost_column_stays_beside_one_named_as_the_cost()
    {
        var sheet = ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes("Anbar,Kod,Qalıq,Xqiy,Maya dəyəri (ƏDV-siz)\nDepo,P-1,5,10,9\n"), OpeningFileReader.Limits).Value;
        var memory = new ImportMemory([new ImportRemembered(string.Empty, ImportRemembered.MarkOf("Xqiy"), "unitCost")]);
        var choice = ImportChoice.Parse("4:characteristic", null).Value;

        Assert.Empty(OpeningFileReader.New(memory, sheet, choice, seesCost: false, keepsSeries: true));
        Assert.Single(OpeningFileReader.New(memory, sheet, choice, seesCost: true, keepsSeries: true));
    }

    [Theory]
    [InlineData("Mağaza", "A-001")]
    [InlineData("MAĞAZA", "A-001")]
    [InlineData("iki", "A-002")]
    // The code of one warehouse wins over the name of another.
    [InlineData("A-001", "A-001")]
    public void A_warehouse_is_named_by_its_code_or_its_name(string written, string code)
    {
        var row = Assert.Single(Named($"{written},P-1,1,1", Shop("A-001", "Mağaza"), Shop("A-002", "İki"), Shop("A-003", "A-001")));

        Assert.Empty(row.Errors);
        Assert.Equal((code, code), (row.Warehouse!.Code, row.WarehouseCode));
    }

    [Theory]
    [InlineData("Anbar")]
    // The name and the code of a warehouse that is switched off name none.
    [InlineData("Depo")]
    [InlineData("OLD")]
    public void A_warehouse_that_is_not_known_is_refused_with_the_ones_there_are(string written)
    {
        var row = Assert.Single(Named($"{written},P-1,1,1", Shop("B", "Two"), Shop("A", "One"), Shop("OLD", "Depo", isActive: false)));

        var error = Assert.Single(row.Errors);
        Assert.Equal(("inventory.opening_row_warehouse", written), (error.Code, error.Typed));
        Assert.Equal(["A (One)", "B (Two)"], error.Warehouses!);
        Assert.Equal(written, row.WarehouseCode);
    }

    [Fact]
    public void A_name_that_two_warehouses_have_says_none_of_them()
    {
        var row = Assert.Single(Named("Mağaza,P-1,1,1", Shop("A", "Mağaza"), Shop("B", "mağaza"), Shop("C", "Depo")));

        var error = Assert.Single(row.Errors);
        Assert.Equal("inventory.opening_row_warehouse_name", error.Code);
        Assert.Equal(["A (Mağaza)", "B (mağaza)"], error.Warehouses!);
        Assert.Null(row.Warehouse);
    }

    [Fact]
    public void A_code_that_lost_its_zeros_is_not_read_as_a_name()
    {
        var error = Assert.Single(Assert.Single(Named("7,P-1,1,1", Shop("007", "One"), Shop("B", "7"))).Errors);

        Assert.Equal(("inventory.opening_row_warehouse", "007"), (error.Code, Assert.Single(error.Meant!)));
    }

    [Fact]
    public void Where_there_is_no_warehouse_the_row_names_none()
    {
        var error = Assert.Single(Assert.Single(Named("Depo,P-1,1,1", Shop("OLD", "Depo", isActive: false))).Errors);

        Assert.Equal(("inventory.opening_row_warehouse", null), (error.Code, error.Warehouses));
    }

    [Fact]
    public void Only_the_first_warehouses_are_named_where_there_are_many()
    {
        var shops = Enumerable.Range(1, 11).Select(number => Shop($"A-{number:00}", $"Shop {number}")).ToArray();

        var named = Assert.Single(Assert.Single(Named("Depo,P-1,1,1", shops)).Errors).Warehouses!;

        Assert.Equal((11, "A-10 (Shop 10)", "…"), (named.Count, named[9], named[10]));
    }

    [Fact]
    public void A_product_twice_in_one_warehouse_is_found_by_name_and_by_code()
    {
        var rows = Named("A,P-1,1,1\nMağaza,P-1,2,1", Shop("A", "Mağaza"));

        Assert.All(rows, row => Assert.Equal("metadata.import_duplicate_row", Assert.Single(row.Errors).Code));
    }

    private static OpeningWarehouse Shop(string code, string name, bool isActive = true) => new(Guid.CreateVersion7(), code, name, isActive);

    private static IReadOnlyList<OpeningFileRow> Named(string lines, params OpeningWarehouse[] warehouses)
    {
        var rows = Read($"{Header}\n{lines}").Value;
        OpeningFileReader.Resolve(
            rows, warehouses.ToDictionary(warehouse => warehouse.Code), new[] { Goods }.ToDictionary(product => product.Code));
        return rows;
    }

    private static ErpCore.SharedKernel.Result<IReadOnlyList<OpeningFileRow>> Read(string csv, string? columns, string? warehouse) =>
        OpeningFileReader.Read(
            ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes(csv), OpeningFileReader.Limits).Value, ImportChoice.Parse(columns, null).Value, warehouse);

    private static OpeningBook Held(decimal quantity, decimal cost) =>
        OpeningBook.Nothing with { Quantity = quantity, ProductQuantity = quantity, Cost = cost };

    private static IReadOnlyList<OpeningFileRow> Rows(string csv, OpeningValues? values = null)
    {
        var rows = Read(csv).Value;
        OpeningFileReader.Resolve(
            rows,
            new Dictionary<string, OpeningWarehouse>
            {
                ["MAIN"] = Main,
                ["CLOSED"] = new(Guid.CreateVersion7(), "CLOSED", "Closed", IsActive: false),
            },
            new[] { Goods, Product("P-2"), Product("OLD", isActive: false), Product("WORK", ProductKinds.Service) }
                .ToDictionary(product => product.Code),
            values);
        return rows;
    }

    private static ErpCore.SharedKernel.Result<IReadOnlyList<OpeningFileRow>> Read(string csv) =>
        OpeningFileReader.Read(ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes(csv), OpeningFileReader.Limits).Value);

    private static ImportCell[] Cells(string row) => [.. row.Split(',').Select(text => new ImportCell(ImportCellKind.Text, text))];

    private static ProductInfo Product(string code, string kind = ProductKinds.Goods, bool isActive = true) =>
        new(Guid.CreateVersion7(), code, kind, "pcs", "18", isActive, code);
}
