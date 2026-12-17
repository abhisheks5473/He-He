namespace Saraj.Platform.Tests;

/// <summary>
/// Tests that show windows, capture the screen or send input run one class at a time: in parallel, one test's
/// window can cover another's, or catch its keys.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class OneAtATime
{
    public const string Name = "Desktop";
}
