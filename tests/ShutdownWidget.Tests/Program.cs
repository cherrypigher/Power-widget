using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ShutdownWidget.Tests;

internal static class Program
{
    private static async Task<int> Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        var tests = new List<(string Name, Func<Task> Body)>();
        tests.AddRange(CountdownControllerTests.All());
        tests.AddRange(FormattingAndRulesTests.All());
        tests.AddRange(WindowsShutdownServiceTests.All());
        tests.AddRange(MiniWidgetTests.All());
        tests.AddRange(LifecycleTests.All());

        var passed = 0;
        var failed = 0;

        Console.WriteLine($"ShutdownWidget.Core tests  |  {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        Console.WriteLine(new string('-', 72));

        foreach (var (name, body) in tests)
        {
            try
            {
                await body();
                passed++;
                Console.WriteLine($"PASS  {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"FAIL  {name}");
                Console.WriteLine($"      {ex.GetType().Name}: {ex.Message}");
            }
        }

        Console.WriteLine(new string('-', 72));
        Console.WriteLine($"Total: {tests.Count}   Passed: {passed}   Failed: {failed}");
        Console.WriteLine("Note: all tests use fake clock / fake shutdown service; no real shutdown was scheduled.");
        return failed == 0 ? 0 : 1;
    }
}

internal sealed class CheckFailedException : Exception
{
    public CheckFailedException(string message) : base(message)
    {
    }
}

internal static class Check
{
    public static void True(bool condition, string what)
    {
        if (!condition)
        {
            throw new CheckFailedException($"expected TRUE: {what}");
        }
    }

    public static void False(bool condition, string what)
    {
        if (condition)
        {
            throw new CheckFailedException($"expected FALSE: {what}");
        }
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new CheckFailedException($"{what}: expected <{expected}> but was <{actual}>");
        }
    }

    public static void Near(double expected, double actual, double tolerance, string what)
    {
        if (double.IsNaN(actual) || Math.Abs(expected - actual) > tolerance)
        {
            throw new CheckFailedException($"{what}: expected {expected} +/- {tolerance} but was {actual}");
        }
    }

    public static void Null(object? value, string what)
    {
        if (value is not null)
        {
            throw new CheckFailedException($"{what}: expected null but was <{value}>");
        }
    }

    public static void NotNull(object? value, string what)
    {
        if (value is null)
        {
            throw new CheckFailedException($"{what}: expected non-null");
        }
    }

    public static void Contains(string haystack, string needle, string what)
    {
        if (!haystack.Contains(needle, StringComparison.Ordinal))
        {
            throw new CheckFailedException($"{what}: expected to find <{needle}> in <{haystack}>");
        }
    }

    public static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string what)
    {
        var expectedList = expected.ToList();
        var actualList = actual.ToList();
        if (!expectedList.SequenceEqual(actualList))
        {
            throw new CheckFailedException(
                $"{what}: expected [{string.Join(", ", expectedList)}] but was [{string.Join(", ", actualList)}]");
        }
    }
}
