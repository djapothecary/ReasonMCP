namespace ReasonMCP.Agents.Review
{
    /// <summary>One confirmed violation of a review rule</summary>
    public sealed record ReviewFinding(
        ReviewRule Rule,
        string FileName,
        int Line,
        string Problem,
        string Code
    );

    /// <summary>A rule of the review, with the cost of breaking it</summary>
    public sealed record ReviewRule(
        string Name,
        int Penalty,
        string Fix
    )
    {
        public static readonly ReviewRule CaptiveDependency = new(
            "Captive dependency", 40,
            "Make the longer-lived service scoped, or create a scope with IServiceScopeFactory where the scoped service is used."
        );

        public static readonly ReviewRule MutableDependency = new(
            "Dependency can be replaced after construction", 15,
            "Take it as a constructor parameter and keep it in a readonly field or get-only property."
        );

        public static readonly ReviewRule BlockingCall = new(
            "Blocks on async work", 25,
            "Use await, and make the calling method async."
        );

        public static readonly ReviewRule AsyncVoid = new(
            "async void", 25,
            "Return Task instead, so callers can await it and see its exceptions."
        );

        public static readonly ReviewRule MissingAwait = new(
            "Async call is not awaited", 20,
            "Await the call. If it must run on its own, write '_ =' and handle its exceptions."
        );
    }

    public sealed record SourceFile(string FileName, string Content);

    /// <summary>What was checked and what was found. The score is worked out from the findings alone.</summary>
    public sealed record ReviewResult(
        IReadOnlyList<ReviewFinding> Findings,
        int FileCount,
        bool HasSyntaxErrors
    )
    {
        private const int RepeatPenalty = 5;

        public bool Passed => Findings.Count == 0;

        /// <summary>The first problem of each kind costs the most: one habit repeated is not many different problems</summary>
        public int Score => Math.Max(1, 100 - Findings
            .GroupBy(finding => finding.Rule)
            .Sum(group => group.Key.Penalty + (group.Count() - 1) * RepeatPenalty));
    }
}
