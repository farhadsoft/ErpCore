using System.Diagnostics;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Infrastructure;

namespace ErpCore.Modules.Catalog.Tests;

/// <summary>What the rows of a file are told about their articles, when a filler such as "-" stands on all of them.</summary>
public sealed class ProductArticleFileNotesTests
{
    [Fact]
    public void Five_thousand_rows_of_one_article_keep_ten_rows_each_and_count_the_rest()
    {
        (int Index, string Article, string Key)[] typed = [.. Enumerable.Range(0, 5_000).Select(index => (index, "-", "-"))];
        ArticleHolder[] first = [.. Enumerable.Range(1, 3).Select(n => new ArticleHolder(Guid.NewGuid(), $"A-{n}", "There", false))];
        var holders = new Dictionary<string, SameArticle> { ["-"] = new(UniqueArticle: false, Total: 5_000, first) };
        var clock = Stopwatch.StartNew();

        var notes = ProductArticles.FileNotes(typed, holders, unique: false);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
        Assert.Equal(5_000, notes.Count);
        Assert.All(notes.Values, said =>
        {
            Assert.Equal(["catalog.article_taken", "catalog.article_in_file"], said.Select(note => note.Error.Code));
            Assert.Equal(5_000, said[0].Error.Extensions!["total"]);
            Assert.Equal(ProductArticles.NamedRows, said[1].Rows.Count);
            Assert.Equal(4_999, said[1].Error.Extensions!["total"]);
        });
        // A row never names itself.
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], notes[0][1].Rows);
        Assert.Equal([0, 1, 2, 3, 4, 6, 7, 8, 9, 10], notes[5][1].Rows);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8, 9], notes[4_999][1].Rows);
    }

    [Fact]
    public void A_row_alone_with_an_article_nothing_carries_is_told_nothing()
    {
        var notes = ProductArticles.FileNotes([(0, "a", "a"), (1, "B", "b"), (2, "b", "b")], new Dictionary<string, SameArticle>(), unique: true);

        Assert.Equal([1, 2], notes.Keys);
        Assert.All(notes.Values, said => Assert.True(Assert.Single(said).Refuses));
    }
}
