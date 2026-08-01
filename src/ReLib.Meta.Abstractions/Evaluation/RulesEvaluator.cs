namespace ReLib.Meta.Abstractions.Evaluation;

using Components;
using Libraries;

/// <summary>Evaluates <see cref="LaunchRule"/> against an <see cref="EvaluationContext"/>
/// to determine which libraries and arguments should be included at launch time.
/// Pure string-comparison logic with no OS detection or file I/O.</summary>
public static class RulesEvaluator
{
    /// <summary>Evaluate whether a set of rules allows the current platform.
    /// <para>Rules are evaluated in order. The first matching rule's action wins.
    /// Empty rules = implicitly allowed.</para></summary>
    public static bool IsAllowed(IReadOnlyList<LaunchRule> rules, EvaluationContext ctx)
    {
        if (rules == null || rules.Count == 0)
            return true;

        foreach (var rule in rules)
        {
            if (RuleMatches(rule, ctx))
                return string.Equals(rule.Action, "allow", StringComparison.OrdinalIgnoreCase);
        }

        // No rule matched — default behaviour depends on the ruleset:
        // A rules list with at least one rule means "deny by default" per Mojang spec:
        // if no rule matches, the element is excluded.
        return false;
    }

    /// <summary>Filter libraries by evaluating their rules. Libraries with no rules are
    /// always included. Libraries whose rules disallow the current platform are excluded.</summary>
    public static IEnumerable<LibraryEntry> FilterLibraries(
        IEnumerable<LibraryEntry> libraries, EvaluationContext ctx)
    {
        foreach (var lib in libraries)
        {
            if (IsAllowed(lib.Rules, ctx))
                yield return lib;
        }
    }

    /// <summary>Evaluate ruled arguments against the context, returning flat string lists
    /// for each argument whose rules pass (or that has no rules). Arguments with rules
    /// that do not match are excluded entirely.</summary>
    public static IEnumerable<string> EvaluateArguments(
        IEnumerable<RuledArgument> args, EvaluationContext ctx)
    {
        foreach (var arg in args)
        {
            if (IsAllowed(arg.Rules, ctx))
            {
                foreach (var value in arg.Values)
                    yield return value;
            }
        }
    }

    /// <summary>Check whether a single rule matches the given context.</summary>
    private static bool RuleMatches(LaunchRule rule, EvaluationContext ctx)
    {
        // Feature check: if the rule requires a feature that isn't enabled, no match.
        if (rule.Feature != null)
        {
            if (ctx.Features == null || !ctx.Features.Contains(rule.Feature))
                return false;
        }

        // OS check: if the rule specifies an OS, it must match the current OS.
        if (rule.OsName != null)
        {
            if (!Platform.OsNameMatches(rule.OsName, ctx.OsName))
                return false;
        }

        // Arch check: if the rule specifies an architecture, it must match.
        if (rule.OsArch != null)
        {
            if (ctx.OsArch == null ||
                !string.Equals(rule.OsArch, ctx.OsArch, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        // No restrictions → matches everything (equivalent to "allow all").
        // But if ALL fields were null/empty, this rule has no actual condition,
        // which means it's a bare allow/disallow that always applies.
        return true;
    }
}
