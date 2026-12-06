using Xunit;

// See tests/Joruvo.Core.Tests/TestAssembly.cs: avoid a console-runner assembly-load race.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
