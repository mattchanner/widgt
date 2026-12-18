// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Tests;

/// <summary>Assertions that carry a note, for failures that need context such as a response body or a file name.</summary>
internal static class Expect
{
    /// <summary>Fails with <paramref name="note"/> unless <paramref name="actual"/> equals <paramref name="expected"/>.</summary>
    public static void Equal<T>(T expected, T actual, string note)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            Assert.Fail($"Expected {expected}, but was {actual}.{Environment.NewLine}{note}");
        }
    }
}
