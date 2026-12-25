using System.Reflection;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Handlers;

namespace ErpCore.Modules.Ledger.Tests;

/// <summary>The check for documents without a journal entry covers every message the ledger posts from (ERPCO-651).</summary>
public sealed class JournalMessagesTests
{
    [Fact]
    public void Every_message_a_handler_takes_has_a_line()
    {
        var handled = typeof(LedgerHandlers).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(method => method.GetParameters()[0].ParameterType)
            .ToHashSet();

        Assert.True(handled.Count >= 14, $"Expected the ledger's handlers, found {handled.Count}.");
        Assert.Equal(handled.Select(type => type.Name).Order(), JournalMessages.SourceTypes.Keys.Select(type => type.Name).Order());
    }

    [Fact]
    public void Every_source_type_belongs_to_one_message()
    {
        var all = typeof(LedgerSourceTypes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!)
            .Order();

        Assert.Equal(all, JournalMessages.SourceTypes.Values.SelectMany(types => types).Order());
    }
}
