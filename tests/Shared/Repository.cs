// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Tests;

/// <summary>Finds files in the repository from a test's output directory.</summary>
internal static class Repository
{
    /// <summary>Gets the folder holding Widgt.slnx.</summary>
    public static string Root()
    {
        for (
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
        {
            if (File.Exists(Path.Combine(directory.FullName, "Widgt.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Could not find the repository root.");
    }

    /// <summary>Gets the path of a sample widget package, such as samples/widgets/life.wgt.</summary>
    public static string Sample(string name) => Path.Combine(Root(), "samples", "widgets", name + ".wgt");
}
