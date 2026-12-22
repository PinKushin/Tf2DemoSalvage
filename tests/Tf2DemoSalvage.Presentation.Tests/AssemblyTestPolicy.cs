// Per-test isolation and in-process parallelism, as in Core.Tests, whose policy file carries the reasoning.
//
// **Missing until 2026-12-21, so the suite ran one test at a time**: 170 s of summed test time in 172 s of wall clock.
// The same fault as D213's, with fixtures here already marked [NonParallelizable] in the belief that it was parallel.
[assembly: Parallelizable(ParallelScope.All)]
[assembly: FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
