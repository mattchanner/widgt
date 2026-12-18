// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Widgt.Core.Model;

namespace Widgt.Data;

/// <summary>The Entity Framework Core context for the Widgt schema.</summary>
public class WidgtDbContext(DbContextOptions<WidgtDbContext> options) : DbContext(options)
{
    public DbSet<Widget> Widgets => Set<Widget>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Widget>(widget =>
        {
            widget.HasIndex(w => w.WidgetId).IsUnique();
            widget.HasIndex(w => w.Slug).IsUnique();
            widget.Property(w => w.WidgetId).HasMaxLength(2048);
            widget.Property(w => w.Slug).HasMaxLength(80);

            widget
                .HasOne(w => w.Author)
                .WithOne(a => a.Widget)
                .HasForeignKey<Author>("WidgetKey")
                .OnDelete(DeleteBehavior.Cascade);
            widget.HasMany(w => w.AccessRequests).WithOne(p => p.Widget).OnDelete(DeleteBehavior.Cascade);
            widget.HasMany(w => w.Contents).WithOne(p => p.Widget).OnDelete(DeleteBehavior.Cascade);
            widget.HasMany(w => w.Descriptions).WithOne(p => p.Widget).OnDelete(DeleteBehavior.Cascade);
            widget.HasMany(w => w.Features).WithOne(p => p.Widget).OnDelete(DeleteBehavior.Cascade);
            widget.HasMany(w => w.Icons).WithOne(p => p.Widget).OnDelete(DeleteBehavior.Cascade);
            widget.HasMany(w => w.Licenses).WithOne(p => p.Widget).OnDelete(DeleteBehavior.Cascade);
            widget.HasMany(w => w.Names).WithOne(p => p.Widget).OnDelete(DeleteBehavior.Cascade);
            widget.HasMany(w => w.Preferences).WithOne(p => p.Widget).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder
            .Entity<FeatureRequest>()
            .HasMany(f => f.Parameters)
            .WithOne(p => p.Feature)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Lets the <c>dotnet ef</c> tools create the context without a host.</summary>
public sealed class WidgtDbContextDesignTimeFactory : IDesignTimeDbContextFactory<WidgtDbContext>
{
    public WidgtDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<WidgtDbContext>().UseSqlite("Data Source=widgt-design.db").Options);
}
