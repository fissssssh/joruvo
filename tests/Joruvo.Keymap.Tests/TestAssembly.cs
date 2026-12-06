using Xunit;

// The xUnit v2 console runner (used when VSTest is blocked by the sandbox) races inside
// AssemblyLoadContext when test collections run in parallel on .NET 10. The suite is small,
// so serial execution is both safer and fast enough.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
