namespace SsasStudio.Ssas.IntegrationTests;

// SCAFFOLDED AND PENDING. This is the two-identity RLS/OLS proof required by
// TASK-0001 acceptance criteria "Metadata retrieval demonstrates OLS-hidden object
// absence for a restricted identity" and "Same reference DAX under two identities
// demonstrates expected RLS difference" (docs/testing/SECURITY_TESTS.md "RLS and OLS").
//
// To unblock and implement this test, the following are required and are NOT currently
// available in this environment (see docs/tasks/TASK-0001, "Blockers"):
//   1. Two named Windows identities (e.g. two AD accounts, or two local Windows accounts
//      if testing on this single non-domain machine) that are members of two different
//      SSAS roles on a controlled non-production Tabular model.
//   2. At least one SSAS role with a Row-Level Security filter that produces a visibly
//      different result for the reference query between the two identities.
//   3. At least one SSAS role with an Object-Level Security restriction that hides a
//      table/column/measure from one identity but not the other.
//   4. A way to obtain a delegation-capable WindowsIdentity for each test identity in
//      process (Kerberos constrained delegation in a domain-joined environment is the
//      production path; impersonating two local Windows accounts via
//      WindowsIdentity.RunImpersonated may be sufficient for a same-machine proof, but
//      this has not been verified in this WORKGROUP (non-domain) sandbox -- see
//      docs/architecture/SECURITY.md "Identity decision").
//
// Once available, this test should:
//   - Build two EngineContext instances differing only in EffectiveIdentity.
//   - Call ISsasMetadataService.GetMetadataAsync for both and assert the restricted
//     identity's ModelMetadata is missing at least one table/column/measure that the
//     other identity sees (OLS proof), using AdomdSsasMetadataService unchanged --
//     i.e. proving SSAS filters the schema rowsets itself, with no app-layer diff/trim
//     logic added to the production code to make this test pass.
//   - Call ISsasReferenceQueryService.ExecuteReferenceQueryAsync for both and assert the
//     row values differ according to the configured RLS filter (RLS proof).
public sealed class RlsOlsTwoIdentityProofTests
{
    [Fact(Skip = "Pending a second controlled identity and RLS/OLS-configured test model; see class remarks.")]
    public Task Metadata_ForRestrictedIdentity_OmitsOlsHiddenObjects()
    {
        return Task.CompletedTask;
    }

    [Fact(Skip = "Pending a second controlled identity and RLS/OLS-configured test model; see class remarks.")]
    public Task ReferenceQuery_ForTwoIdentities_ReturnsDifferentRlsFilteredRows()
    {
        return Task.CompletedTask;
    }
}
