// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

namespace Widgt.Extensions.Tests;

/// <summary>The start-up warning when only some of the scale-out settings are present. Needs no Docker.</summary>
public sealed class ScaleOutWarningTests
{
    private static string[] Warnings(Dictionary<string, string?> settings)
    {
        using var server = new ScaleOutServer(settings);
        _ = server.Server;
        return
        [
            .. server.Logs.Where(l => l.StartsWith("Warning:", StringComparison.Ordinal) && l.Contains("instance")),
        ];
    }

    [Fact]
    public void Only_some_scale_out_settings_log_one_warning_naming_what_is_missing()
    {
        var warning = Assert.Single(
            Warnings(new() { ["Widgt:AzureBlobs:ConnectionString"] = "UseDevelopmentStorage=true" })
        );

        Assert.Contains("Widgt:Redis:Configuration", warning);
        Assert.Contains("ConnectionStrings:WidgtPostgreSql", warning);
        Assert.DoesNotContain("Widgt:AzureBlobs:ConnectionString", warning);
    }

    [Fact]
    public void No_scale_out_settings_log_no_warning()
    {
        Assert.Empty(Warnings([]));
    }
}
