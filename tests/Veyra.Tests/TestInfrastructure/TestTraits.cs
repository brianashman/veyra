namespace Veyra.Tests.TestInfrastructure;

/// <summary>
/// Standard xUnit trait keys and values matching docs/architecture/09-testing-and-validation.md §3.
/// </summary>
public static class TestTraits
{
    public const string Category = "Category";
    public const string Speed = "Speed";

    public static class Categories
    {
        public const string Unit = "Unit";
        public const string Property = "Property";
        public const string Invariant = "Invariant";
        public const string Snapshot = "Snapshot";
        public const string Determinism = "Determinism";
        public const string Realism = "Realism";
        public const string Safety = "Safety";
        public const string Cli = "Cli";
        public const string Gui = "Gui";
        public const string Aot = "Aot";
        public const string Fuzz = "Fuzz";
    }

    public static class Speeds
    {
        public const string Fast = "Fast";
        public const string Slow = "Slow";
    }
}
