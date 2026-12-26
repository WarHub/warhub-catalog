using Xunit.Sdk;
using Xunit.v3;

// A command reads the environment and writes to the console, and the process has one of each. Two tests that both set
// GITHUB_OUTPUT got each other's lines.
[assembly: Parallelization(Mode = ParallelMode.None)]
