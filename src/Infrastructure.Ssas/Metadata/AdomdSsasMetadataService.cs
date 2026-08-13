using System.Data;
using System.Linq;
using Microsoft.AnalysisServices.AdomdClient;
using Microsoft.Extensions.Logging;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Infrastructure.Ssas.Connections;
using SsasStudio.Infrastructure.Ssas.Diagnostics;
using SsasStudio.Infrastructure.Ssas.Identity;

namespace SsasStudio.Infrastructure.Ssas.Metadata;

public sealed class AdomdSsasMetadataService : ISsasMetadataService
{
    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ILogger<AdomdSsasMetadataService> _logger;

    public AdomdSsasMetadataService(
        ICallerIdentityAccessor callerIdentityAccessor,
        ILogger<AdomdSsasMetadataService> logger)
    {
        _callerIdentityAccessor = callerIdentityAccessor;
        _logger = logger;
    }

    public async Task<ModelMetadata> GetMetadataAsync(EngineContext context, CancellationToken cancellationToken)
    {
        var delegationIdentity = _callerIdentityAccessor.TryGetDelegationCapableWindowsIdentity();

        _logger.LogInformation(
            "Retrieving SSAS metadata. correlationId={CorrelationId} connectionId={ConnectionId} identitySource={IdentitySource}",
            context.CorrelationId, context.ConnectionId, context.Identity.Source);

        try
        {
            return await ImpersonationRunner.RunAsync(
                delegationIdentity,
                () => RetrieveMetadata(context, cancellationToken),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not SsasOperationException)
        {
            var classified = SsasErrorClassifier.Classify(ex);
            _logger.LogWarning(
                "SSAS metadata retrieval failed. correlationId={CorrelationId} errorCode={ErrorCode}",
                context.CorrelationId, classified.ErrorCode);
            throw classified;
        }
    }

    private ModelMetadata RetrieveMetadata(EngineContext context, CancellationToken cancellationToken)
    {
        var connectionString = SsasConnectionStringFactory.Build(context.Server, context.Catalog, 60);

        using var connection = new AdomdConnection(connectionString);
        connection.Open();
        cancellationToken.ThrowIfCancellationRequested();

        var cubeName = ReadCubeName(connection);
        cancellationToken.ThrowIfCancellationRequested();

        // TASK-0003: sourced from TMSCHEMA_TABLES/TMSCHEMA_COLUMNS/TMSCHEMA_MEASURES
        // (Tabular Object Model DMVs) instead of MDSCHEMA_DIMENSIONS/MDSCHEMA_HIERARCHIES/
        // MDSCHEMA_MEASURES. TMSCHEMA_TABLES.ID is the authoritative join key; unlike the
        // MDSCHEMA_* rowsets these are one row per table/column/measure (no per-cube/
        // perspective-context duplication to dedupe).
        var tables = ReadTables(connection);
        cancellationToken.ThrowIfCancellationRequested();

        var (columnsByTableId, columnsById) = ReadColumnsByTable(connection);
        cancellationToken.ThrowIfCancellationRequested();

        var measuresByTableId = ReadMeasuresByTable(connection);
        cancellationToken.ThrowIfCancellationRequested();

        // TASK-0017: TMSCHEMA_HIERARCHIES/TMSCHEMA_LEVELS, resolved against the SAME
        // already-type-mapped, already-filtered column set columnsById above -- never a
        // second TMSCHEMA_COLUMNS query, never a second TabularDataTypeMapper resolution.
        var hierarchiesByTableId = ReadHierarchiesByTable(connection, columnsById);

        var tableMetadata = tables
            .Select(table => new TableMetadata(
                table.Name,
                table.IsVisible,
                columnsByTableId.TryGetValue(table.Id, out var columns) ? columns : Array.Empty<ColumnMetadata>(),
                measuresByTableId.TryGetValue(table.Id, out var measures) ? measures : Array.Empty<MeasureMetadata>(),
                hierarchiesByTableId.TryGetValue(table.Id, out var hierarchies) ? hierarchies : Array.Empty<HierarchyMetadata>()))
            .ToList();

        return new ModelMetadata(context.ConnectionId, cubeName, tableMetadata, DateTimeOffset.UtcNow);
    }

    private static string ReadCubeName(AdomdConnection connection)
    {
        var cubes = connection.GetSchemaDataSet("MDSCHEMA_CUBES", null);
        foreach (DataRow row in cubes.Tables[0].Rows)
        {
            var isCube = row.Table.Columns.Contains("CUBE_TYPE")
                && string.Equals(row["CUBE_TYPE"]?.ToString(), "CUBE", StringComparison.OrdinalIgnoreCase);
            if (isCube)
            {
                return row["CUBE_NAME"]?.ToString() ?? string.Empty;
            }
        }

        return cubes.Tables[0].Rows.Count > 0
            ? cubes.Tables[0].Rows[0]["CUBE_NAME"]?.ToString() ?? string.Empty
            : string.Empty;
    }

    private List<(int Id, string Name, bool IsVisible)> ReadTables(AdomdConnection connection)
    {
        var result = new List<(int Id, string Name, bool IsVisible)>();

        using var command = new AdomdCommand("SELECT [ID],[Name],[IsHidden] FROM $SYSTEM.TMSCHEMA_TABLES", connection);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var name = reader["Name"] as string;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var id = Convert.ToInt32(reader["ID"]);
            var isVisible = reader["IsHidden"] is not bool isHidden || !isHidden;
            result.Add((id, name, isVisible));
        }

        return result;
    }

    /// <summary>
    /// One query, one pass: builds both the existing by-table projection AND (new) a
    /// by-column-ID lookup, so a level's <c>TMSCHEMA_LEVELS.ColumnID</c> can be resolved
    /// against this SAME authoritative, already-type-mapped, already-filtered column set
    /// in <see cref="ReadHierarchiesByTable"/> -- never a second <c>TMSCHEMA_COLUMNS</c>
    /// query, never a second <c>TabularDataTypeMapper</c> resolution.
    /// </summary>
    private (Dictionary<int, List<ColumnMetadata>> ColumnsByTableId, Dictionary<int, (int TableId, ColumnMetadata Column)> ColumnsById) ReadColumnsByTable(AdomdConnection connection)
    {
        // TMSCHEMA_COLUMNS.Type is the Tabular Object Model ColumnType enum: 1=Data,
        // 2=Calculated, 3=RowNumber, 4=CalculatedTableColumn. RowNumber columns are a
        // synthetic per-table system column (always IsHidden=True in practice, but
        // excluded by Type here defensively too, not just by the hidden flag) and must
        // never be offered as an insertable field.
        const int columnTypeData = 1;
        const int columnTypeCalculated = 2;

        var result = new Dictionary<int, List<ColumnMetadata>>();
        var byId = new Dictionary<int, (int TableId, ColumnMetadata Column)>();
        var sortTargets = new List<(int ColumnId, int TableId, int SortById)>();

        using var command = new AdomdCommand(
            "SELECT [ID],[TableID],[ExplicitName],[InferredName],[ExplicitDataType],[InferredDataType],[IsHidden],[Type],[SortByColumnID] FROM $SYSTEM.TMSCHEMA_COLUMNS",
            connection);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var columnType = Convert.ToInt32(reader["Type"]);
            if (columnType != columnTypeData && columnType != columnTypeCalculated)
            {
                continue;
            }

            var explicitName = reader["ExplicitName"] as string;
            var inferredName = reader["InferredName"] as string;
            var name = !string.IsNullOrEmpty(explicitName) ? explicitName : inferredName;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            string dataType;
            try
            {
                dataType = TabularDataTypeMapper.ResolveEffective(
                    Convert.ToInt32(reader["ExplicitDataType"]),
                    Convert.ToInt32(reader["InferredDataType"]));
            }
            catch (UnmappedTabularDataTypeException ex)
            {
                // Fail safe, not silent-wrong: never guess "string" for a data type this
                // project has not proven a mapping for (see docs/architecture/
                // DAX_COMPILER.md "Safety and reliability"). Excluding just this one
                // column keeps the rest of the table's metadata usable instead of failing
                // the whole request for one unmapped edge-case column.
                _logger.LogWarning(
                    ex,
                    "Excluding column from metadata: unmapped Tabular DataType code. tableId={TableId} column={ColumnName} tomDataType={TomDataType}",
                    reader["TableID"], name, ex.TomDataType);
                continue;
            }

            var id = Convert.ToInt32(reader["ID"]);
            var tableId = Convert.ToInt32(reader["TableID"]);
            var isVisible = reader["IsHidden"] is not bool isHidden || !isHidden;

            if (!result.TryGetValue(tableId, out var list))
            {
                list = new List<ColumnMetadata>();
                result[tableId] = list;
            }

            var column = new ColumnMetadata(name, dataType, isVisible);
            list.Add(column);
            byId[id] = (tableId, column);

            // TASK-0021: kept for the second pass below. SortByColumnID points at another
            // column's ID, which cannot be resolved while that column may still be unread.
            var sortByRaw = reader["SortByColumnID"];
            if (sortByRaw is not null && sortByRaw is not DBNull)
            {
                var sortById = Convert.ToInt32(sortByRaw);
                if (sortById != 0)
                {
                    // Every rejection rule lives in SortByColumnResolver, so the fail-closed
                    // behavior has one place to read and one place to test.
                    sortTargets.Add((id, tableId, sortById));
                }
            }
        }

        SortByColumnResolver.Resolve(sortTargets, result, byId);

        return (result, byId);
    }

    private Dictionary<int, List<MeasureMetadata>> ReadMeasuresByTable(AdomdConnection connection)
    {
        var result = new Dictionary<int, List<MeasureMetadata>>();

        using var command = new AdomdCommand(
            "SELECT [TableID],[Name],[DataType],[FormatString],[IsHidden] FROM $SYSTEM.TMSCHEMA_MEASURES",
            connection);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var name = reader["Name"] as string;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            string dataType;
            try
            {
                dataType = TabularDataTypeMapper.Map(Convert.ToInt32(reader["DataType"]));
            }
            catch (UnmappedTabularDataTypeException ex)
            {
                // See the matching comment in ReadColumnsByTable: exclude rather than
                // silently mislabel the measure's type.
                _logger.LogWarning(
                    ex,
                    "Excluding measure from metadata: unmapped Tabular DataType code. tableId={TableId} measure={MeasureName} tomDataType={TomDataType}",
                    reader["TableID"], name, ex.TomDataType);
                continue;
            }

            var tableId = Convert.ToInt32(reader["TableID"]);
            var isVisible = reader["IsHidden"] is not bool isHidden || !isHidden;
            var formatString = reader["FormatString"] as string;

            if (!result.TryGetValue(tableId, out var list))
            {
                list = new List<MeasureMetadata>();
                result[tableId] = list;
            }

            list.Add(new MeasureMetadata(
                name,
                isVisible,
                dataType,
                string.IsNullOrEmpty(formatString) ? null : formatString));
        }

        return result;
    }

    /// <summary>
    /// TASK-0017: TMSCHEMA_HIERARCHIES/TMSCHEMA_LEVELS -- Tabular natural hierarchies,
    /// resolved one level at a time to their underlying column via <paramref
    /// name="columnsById"/> (the same authoritative, already-type-mapped, already-filtered
    /// set <see cref="ReadColumnsByTable"/> built; never a second TMSCHEMA_COLUMNS query).
    /// Every level in a real Tabular model resolves to exactly one column (no composite-key
    /// levels, unlike Multidimensional), but this still fails safe -- excluding just the
    /// affected level/hierarchy rather than the whole table -- if a level's column was
    /// itself excluded upstream (unmapped data type) or, defensively, if a resolved
    /// column's table ever disagreed with its own hierarchy's table.
    /// </summary>
    private Dictionary<int, List<HierarchyMetadata>> ReadHierarchiesByTable(
        AdomdConnection connection,
        IReadOnlyDictionary<int, (int TableId, ColumnMetadata Column)> columnsById)
    {
        var hierarchies = new List<(int Id, int TableId, string Name, bool IsHidden)>();
        using (var command = new AdomdCommand("SELECT [ID],[TableID],[Name],[IsHidden] FROM $SYSTEM.TMSCHEMA_HIERARCHIES", connection))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = reader["Name"] as string;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var id = Convert.ToInt32(reader["ID"]);
                var tableId = Convert.ToInt32(reader["TableID"]);
                var isHidden = reader["IsHidden"] is bool hidden && hidden;
                hierarchies.Add((id, tableId, name, isHidden));
            }
        }

        var levelsByHierarchyId = new Dictionary<int, List<(int Ordinal, string Name, int ColumnId)>>();
        using (var command = new AdomdCommand("SELECT [HierarchyID],[Ordinal],[Name],[ColumnID] FROM $SYSTEM.TMSCHEMA_LEVELS", connection))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = reader["Name"] as string;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var hierarchyId = Convert.ToInt32(reader["HierarchyID"]);
                var ordinal = Convert.ToInt32(reader["Ordinal"]);
                var columnId = Convert.ToInt32(reader["ColumnID"]);

                if (!levelsByHierarchyId.TryGetValue(hierarchyId, out var list))
                {
                    list = new List<(int Ordinal, string Name, int ColumnId)>();
                    levelsByHierarchyId[hierarchyId] = list;
                }

                list.Add((ordinal, name, columnId));
            }
        }

        var result = new Dictionary<int, List<HierarchyMetadata>>();

        foreach (var hierarchy in hierarchies)
        {
            if (!levelsByHierarchyId.TryGetValue(hierarchy.Id, out var rawLevels))
            {
                continue;
            }

            var resolvedLevels = new List<LevelMetadata>();
            foreach (var level in rawLevels.OrderBy(l => l.Ordinal))
            {
                if (!columnsById.TryGetValue(level.ColumnId, out var resolved))
                {
                    // Excluded upstream by column filtering (unmapped data type, or a
                    // RowNumber/system column type), or genuinely missing -- exclude just
                    // this one level, mirroring ReadColumnsByTable/ReadMeasuresByTable's
                    // "exclude, log, keep going" pattern.
                    _logger.LogWarning(
                        "Excluding level from metadata: underlying column not found in the authorized column set. hierarchyId={HierarchyId} hierarchy={HierarchyName} level={LevelName} columnId={ColumnId}",
                        hierarchy.Id, hierarchy.Name, level.Name, level.ColumnId);
                    continue;
                }

                if (resolved.TableId != hierarchy.TableId)
                {
                    // Defensive, belt-and-suspenders: empirically a Tabular natural
                    // hierarchy's levels always resolve to a column on the hierarchy's own
                    // table, but fail safe -- not silent-wrong -- if that assumption is
                    // ever violated rather than silently attributing a level to the wrong
                    // table.
                    _logger.LogWarning(
                        "Excluding level from metadata: resolved column belongs to a different table than its hierarchy. hierarchyId={HierarchyId} hierarchy={HierarchyName} level={LevelName} hierarchyTableId={HierarchyTableId} columnTableId={ColumnTableId}",
                        hierarchy.Id, hierarchy.Name, level.Name, hierarchy.TableId, resolved.TableId);
                    continue;
                }

                // TASK-0023: the level follows its HIERARCHY's flag alone. It used to also
                // fold in the resolved column's, which inverted the model author's intent --
                // they hide a level's column precisely because the hierarchy is the intended
                // way in, so honoring that flag here removed the level instead of protecting
                // it. On the corporate income statements model that cost 19 of 86 levels and,
                // with them, all 9 fiscal-period hierarchies.
                //
                // OLS is unaffected and still removes a level, through a different door: an
                // OLS-restricted column never appears in this caller's TMSCHEMA_COLUMNS
                // rowset, so the resolution above fails and the level is excluded before
                // reaching here. Hidden and restricted stop being the same thing.
                var isVisible = !hierarchy.IsHidden;
                resolvedLevels.Add(new LevelMetadata(level.Name, isVisible, level.Ordinal, resolved.Column.Name, resolved.Column.DataType));
            }

            if (resolvedLevels.Count == 0)
            {
                continue;
            }

            if (!result.TryGetValue(hierarchy.TableId, out var hierarchyList))
            {
                hierarchyList = new List<HierarchyMetadata>();
                result[hierarchy.TableId] = hierarchyList;
            }

            hierarchyList.Add(new HierarchyMetadata(hierarchy.Name, !hierarchy.IsHidden, resolvedLevels));
        }

        return result;
    }
}
