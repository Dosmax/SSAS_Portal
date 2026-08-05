using System.Runtime.Versioning;

// ADOMD.NET and Windows impersonation are Windows-only; this assembly is never loaded on
// another OS. Declaring this here (rather than suppressing CA1416 broadly) keeps the
// analyzer accurate about the real platform constraint instead of hiding it.
[assembly: SupportedOSPlatform("windows")]
