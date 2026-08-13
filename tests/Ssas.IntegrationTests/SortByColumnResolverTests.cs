using SsasStudio.Domain.Metadata;
using SsasStudio.Infrastructure.Ssas.Metadata;

namespace SsasStudio.Ssas.IntegrationTests;

/// <summary>
/// TASK-0021. The model-defined Sort By Column relation is resolved in a second pass over
/// the TMSCHEMA_COLUMNS rowset. These run offline: they exercise the resolution rules
/// directly, without a live SSAS instance, because the property being proven is a security
/// property ("three different causes must be indistinguishable") that would otherwise rest
/// on a code read alone.
/// </summary>
public class SortByColumnResolverTests
{
    private const int SalesTable = 10;
    private const int GeographyTable = 20;

    private static ColumnMetadata Column(string name, bool visible = true) =>
        new(name, "string", visible);

    /// <summary>
    /// Builds the two views the reader hands the resolver, sharing the same instances --
    /// which is what lets the resolver keep them consistent.
    /// </summary>
    private static (Dictionary<int, List<ColumnMetadata>> ByTable, Dictionary<int, (int TableId, ColumnMetadata Column)> ById) Rowset(
        params (int Id, int TableId, ColumnMetadata Column)[] columns)
    {
        var byTable = new Dictionary<int, List<ColumnMetadata>>();
        var byId = new Dictionary<int, (int TableId, ColumnMetadata Column)>();

        foreach (var (id, tableId, column) in columns)
        {
            if (!byTable.TryGetValue(tableId, out var list))
            {
                list = new List<ColumnMetadata>();
                byTable[tableId] = list;
            }

            list.Add(column);
            byId[id] = (tableId, column);
        }

        return (byTable, byId);
    }

    private static ColumnMetadata Find(Dictionary<int, List<ColumnMetadata>> byTable, int tableId, string name) =>
        byTable[tableId].Single(c => c.Name == name);

    [Fact]
    public void Resolve_SameTableTarget_RecordsTheRelationInBothViews()
    {
        var (byTable, byId) = Rowset(
            (1, SalesTable, Column("Month Name")),
            (2, SalesTable, Column("Month Number", visible: false)));

        SortByColumnResolver.Resolve(new[] { (ColumnId: 1, TableId: SalesTable, SortById: 2) }, byTable, byId);

        // Both views must agree: the compiler reads the per-table list, and the level
        // resolution path reads the by-ID map. A stale copy in either one would mean the
        // same column orders differently depending on how it was reached.
        Assert.Equal("Month Number", Find(byTable, SalesTable, "Month Name").SortByColumnName);
        Assert.Equal("Month Number", byId[1].Column.SortByColumnName);
    }

    [Fact]
    public void Resolve_LeavesTheTargetColumnItselfWithoutARelation()
    {
        var (byTable, byId) = Rowset(
            (1, SalesTable, Column("Month Name")),
            (2, SalesTable, Column("Month Number", visible: false)));

        SortByColumnResolver.Resolve(new[] { (ColumnId: 1, TableId: SalesTable, SortById: 2) }, byTable, byId);

        Assert.Null(Find(byTable, SalesTable, "Month Number").SortByColumnName);
    }

    // The three fail-closed cases. Each has a very different cause -- a model that declares
    // nothing, a model that declares something this compiler cannot express, and a target
    // the caller is not allowed to see -- and all three must produce the identical outcome,
    // or the difference itself becomes an existence oracle for OLS-restricted columns.

    [Fact]
    public void Resolve_TargetAbsentFromTheCallersRowset_LeavesNoRelation()
    {
        // What OLS looks like from here: the target column was filtered out of the caller's
        // TMSCHEMA_COLUMNS rowset entirely, so its ID never entered the map.
        var (byTable, byId) = Rowset((1, SalesTable, Column("Month Name")));

        SortByColumnResolver.Resolve(new[] { (ColumnId: 1, TableId: SalesTable, SortById: 999) }, byTable, byId);

        Assert.Null(Find(byTable, SalesTable, "Month Name").SortByColumnName);
        Assert.Null(byId[1].Column.SortByColumnName);
    }

    [Fact]
    public void Resolve_CrossTableTarget_LeavesNoRelation()
    {
        var (byTable, byId) = Rowset(
            (1, SalesTable, Column("Month Name")),
            (2, GeographyTable, Column("Month Number", visible: false)));

        SortByColumnResolver.Resolve(new[] { (ColumnId: 1, TableId: SalesTable, SortById: 2) }, byTable, byId);

        Assert.Null(Find(byTable, SalesTable, "Month Name").SortByColumnName);
    }

    [Fact]
    public void Resolve_SelfReference_LeavesNoRelation()
    {
        var (byTable, byId) = Rowset((1, SalesTable, Column("Month Name")));

        SortByColumnResolver.Resolve(new[] { (ColumnId: 1, TableId: SalesTable, SortById: 1) }, byTable, byId);

        Assert.Null(Find(byTable, SalesTable, "Month Name").SortByColumnName);
    }

    [Fact]
    public void Resolve_TheThreeRejectedCauses_AreIndistinguishableFromDeclaringNothing()
    {
        // Same column, same table, four causes, one observable outcome. Nothing about the
        // resolved metadata -- and therefore nothing about the compiled query or the
        // response -- can tell a caller which of the four applied.
        static ColumnMetadata ResolveOne(int? sortById, int targetTableId)
        {
            var columns = new List<(int, int, ColumnMetadata)> { (1, SalesTable, Column("Month Name")) };
            if (targetTableId != 0)
            {
                columns.Add((2, targetTableId, Column("Month Number", visible: false)));
            }

            var (byTable, byId) = Rowset(columns.ToArray());
            if (sortById is not null)
            {
                SortByColumnResolver.Resolve(new[] { (1, SalesTable, sortById.Value) }, byTable, byId);
            }

            return Find(byTable, SalesTable, "Month Name");
        }

        var declaresNothing = ResolveOne(null, 0);
        var absentTarget = ResolveOne(999, 0);
        var crossTable = ResolveOne(2, GeographyTable);
        var selfReference = ResolveOne(1, 0);

        Assert.Equal(declaresNothing, absentTarget);
        Assert.Equal(declaresNothing, crossTable);
        Assert.Equal(declaresNothing, selfReference);
    }

    [Fact]
    public void Resolve_ManyRelationsInOneTable_EachLandsOnItsOwnColumn()
    {
        // The per-table list is patched by position. Two columns that resolve in the same
        // pass must not swap or overwrite each other's relation.
        var (byTable, byId) = Rowset(
            (1, SalesTable, Column("Month Name")),
            (2, SalesTable, Column("Month Number", visible: false)),
            (3, SalesTable, Column("Quarter Name")),
            (4, SalesTable, Column("Quarter Number", visible: false)));

        SortByColumnResolver.Resolve(
            new[] { (1, SalesTable, 2), (3, SalesTable, 4) },
            byTable,
            byId);

        Assert.Equal("Month Number", Find(byTable, SalesTable, "Month Name").SortByColumnName);
        Assert.Equal("Quarter Number", Find(byTable, SalesTable, "Quarter Name").SortByColumnName);
        Assert.Null(Find(byTable, SalesTable, "Month Number").SortByColumnName);
        Assert.Null(Find(byTable, SalesTable, "Quarter Number").SortByColumnName);
    }

    [Fact]
    public void Resolve_ChainedRelation_ResolvesEachHopAgainstItsOwnTarget()
    {
        // No chain exists in the corporate model today (measured), but the resolver must not
        // depend on that: whichever order the rowset arrives in, a column's relation names
        // its own direct target and never inherits the next hop's.
        var (byTable, byId) = Rowset(
            (1, SalesTable, Column("Month Name")),
            (2, SalesTable, Column("Month Number", visible: false)),
            (3, SalesTable, Column("Month Key", visible: false)));

        SortByColumnResolver.Resolve(
            new[] { (2, SalesTable, 3), (1, SalesTable, 2) },
            byTable,
            byId);

        Assert.Equal("Month Number", Find(byTable, SalesTable, "Month Name").SortByColumnName);
        Assert.Equal("Month Key", Find(byTable, SalesTable, "Month Number").SortByColumnName);
    }
}
