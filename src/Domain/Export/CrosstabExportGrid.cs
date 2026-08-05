using SsasStudio.Domain.Query;

namespace SsasStudio.Domain.Export;

/// <summary>
/// Flattens an already-authorized, already-transformed <see cref="QueryResult"/> into a
/// plain header-rows/data-rows/notes grid, shared by both <see cref="ICsvExportGenerator"/>
/// and <see cref="IXlsxExportGenerator"/> so the exact same subtotal/grand-total/
/// rolled-up-field/display-value rendering rules apply identically to both formats (AC-13
/// "CSV/XLSX reflect authorized visible crosstab, filters, totals, formats, and limits").
///
/// Layout: one header row per column field (nested column headers, each column axis
/// member's label repeated across the measure columns it spans), then one final header row
/// carrying the row field captions (left) and measure captions (repeated per column axis
/// member); then one data row per row axis member, leading with that member's own field
/// labels followed by every column axis member's cell values for every measure, in the
/// same order <see cref="QueryResult.RowAxis"/>/<see cref="QueryResult.ColumnAxis"/>/
/// <see cref="QueryResult.Cells"/> already use. A rolled-up field (subtotal/grand-total
/// boundary, per <see cref="AxisMember.FieldIsRolledUp"/>) renders as "Total"/"Grand
/// Total" rather than a blank cell, so a subtotal row/column is never confused with a
/// genuinely-blank detail value (mirrors the same distinction <c>AxisMember</c>'s own doc
/// comment requires of every consumer). <see cref="QueryResult.Warnings"/> (which already
/// describe any row/column/cell-limit truncation and suppression) are carried through as
/// trailing notes, after a blank separator row, so the export visibly reflects the same
/// limits the interactive crosstab does -- never silently different content.
/// </summary>
public static class CrosstabExportGrid
{
    private const string SubtotalLabel = "Total";
    private const string GrandTotalLabel = "Grand Total";

    public sealed class Grid
    {
        public Grid(
            IReadOnlyList<IReadOnlyList<string>> headerRows,
            IReadOnlyList<IReadOnlyList<string>> dataRows,
            IReadOnlyList<string> notes)
        {
            HeaderRows = headerRows;
            DataRows = dataRows;
            Notes = notes;
        }

        public IReadOnlyList<IReadOnlyList<string>> HeaderRows { get; }

        public IReadOnlyList<IReadOnlyList<string>> DataRows { get; }

        public IReadOnlyList<string> Notes { get; }

        /// <summary>All rows in file order: header rows, then data rows, then (if any
        /// notes) one blank separator row followed by one note per row. Shared by both
        /// generators so neither can drift from the other's row assembly.</summary>
        public IEnumerable<IReadOnlyList<string>> AllRows()
        {
            foreach (var row in HeaderRows)
            {
                yield return row;
            }

            foreach (var row in DataRows)
            {
                yield return row;
            }

            if (Notes.Count > 0)
            {
                yield return Array.Empty<string>();
                foreach (var note in Notes)
                {
                    yield return new[] { note };
                }
            }
        }
    }

    public static Grid Build(QueryResult result)
    {
        var rowFieldCount = result.RowFields.Count;
        var columnMembers = result.ColumnAxis;
        var measures = result.Measures;
        var columnsPerMember = Math.Max(measures.Count, 1);

        var headerRows = new List<IReadOnlyList<string>>();

        for (var fieldIndex = 0; fieldIndex < result.ColumnFields.Count; fieldIndex++)
        {
            var row = new List<string>();
            for (var i = 0; i < rowFieldCount; i++)
            {
                row.Add(string.Empty);
            }

            foreach (var member in columnMembers)
            {
                var label = FieldLabel(member, fieldIndex);
                for (var m = 0; m < columnsPerMember; m++)
                {
                    row.Add(label);
                }
            }

            headerRows.Add(row);
        }

        var measureHeaderRow = new List<string>();
        for (var i = 0; i < rowFieldCount; i++)
        {
            measureHeaderRow.Add(result.RowFields[i].Caption);
        }

        foreach (var _ in columnMembers)
        {
            if (measures.Count == 0)
            {
                measureHeaderRow.Add(string.Empty);
            }
            else
            {
                foreach (var measure in measures)
                {
                    measureHeaderRow.Add(measure.Caption);
                }
            }
        }

        headerRows.Add(measureHeaderRow);

        var dataRows = new List<IReadOnlyList<string>>();
        for (var r = 0; r < result.RowAxis.Count; r++)
        {
            var rowMember = result.RowAxis[r];
            var rowCells = result.Cells[r];
            var row = new List<string>();

            for (var f = 0; f < rowFieldCount; f++)
            {
                row.Add(FieldLabel(rowMember, f));
            }

            for (var c = 0; c < columnMembers.Count; c++)
            {
                if (measures.Count == 0)
                {
                    // Symmetric with the header-row loop above, which always reserves
                    // columnsPerMember (>= 1) columns per column-axis member even when
                    // there are no measures -- emit the same number of blank cells here so
                    // header and data column counts can never diverge for a caller of this
                    // public utility that reaches it with a zero-measure QueryResult
                    // (unreachable via the live API today, since AnalysisValidator rejects
                    // zero-measure analyses before compilation, but this is a public static
                    // utility with no such guard of its own).
                    for (var m = 0; m < columnsPerMember; m++)
                    {
                        row.Add(string.Empty);
                    }

                    continue;
                }

                var cellValues = rowCells[c];
                foreach (var cell in cellValues)
                {
                    row.Add(cell.Display);
                }
            }

            dataRows.Add(row);
        }

        return new Grid(headerRows, dataRows, result.Warnings);
    }

    private static string FieldLabel(AxisMember member, int fieldIndex)
    {
        if (member.FieldIsRolledUp[fieldIndex])
        {
            return member.IsGrandTotal ? GrandTotalLabel : SubtotalLabel;
        }

        return member.DisplayValues[fieldIndex] ?? string.Empty;
    }
}
