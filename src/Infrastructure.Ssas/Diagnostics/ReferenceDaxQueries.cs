namespace SsasStudio.Infrastructure.Ssas.Diagnostics;

// Fixed, server-defined DAX text only. No request, configuration value, or user input
// ever contributes to this string. This is the whitelist referenced by
// docs/architecture/DAX_COMPILER.md "Safety and reliability" for the Phase 0 proof.
internal static class ReferenceDaxQueries
{
    public const string AdventureWorksInternetSalesTopCategories =
        "EVALUATE " +
        "TOPN(" +
        "5," +
        "SUMMARIZECOLUMNS(" +
        "'Product Category'[Product Category Name]," +
        "\"Internet Total Sales\", [Internet Total Sales]" +
        ")," +
        "[Internet Total Sales], DESC" +
        ")";
}
