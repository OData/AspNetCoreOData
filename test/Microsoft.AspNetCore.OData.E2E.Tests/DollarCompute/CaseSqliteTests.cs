//-----------------------------------------------------------------------------
// <copyright file="CaseSqliteTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.DollarCompute;

public class CaseSqliteTests
{
    [Fact]
    public void Case_FilterOrderByAndPaginationExecuteInSql()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        DbContextOptionsBuilder<CaseSqliteContext> optionsBuilder = new();
        DbContextOptions<CaseSqliteContext> options = optionsBuilder.UseSqlite(connection).Options;
        using CaseSqliteContext db = new(options);
        db.Database.EnsureCreated();
        db.Items.AddRange(
            new CaseSqliteItem { Id = 1, Name = "Delta", Fallback = "Zulu" },
            new CaseSqliteItem { Id = 2, Name = null, Fallback = "Bravo" },
            new CaseSqliteItem { Id = 3, Name = null, Fallback = "Charlie" },
            new CaseSqliteItem { Id = 4, Name = "Alpha", Fallback = "Delta" });
        db.SaveChanges();

        ODataConventionModelBuilder modelBuilder = new();
        modelBuilder.EntitySet<CaseSqliteItem>("Items").EntityType.Property(item => item.Fallback).IsRequired();
        IEdmModel model = modelBuilder.GetEdmModel();
        ODataQueryContext context = new(model, typeof(CaseSqliteItem), null);
        DefaultHttpContext httpContext = new();
        httpContext.Request.QueryString = new("?$compute=case(Name ne null:Name,true:Fallback) as displayName&$filter=displayName ne 'Delta'&$orderby=displayName&$skip=1&$top=2");
        ODataQueryOptions<CaseSqliteItem> queryOptions = new(context, httpContext.Request);
        IQueryable<CaseSqliteItem> query = (IQueryable<CaseSqliteItem>)queryOptions.ApplyTo(db.Items,
            new ODataQuerySettings { HandleNullPropagation = HandleNullPropagationOption.False });

        string sql = query.ToQueryString();
        Assert.Contains("CASE", sql);
        Assert.Contains("WHERE", sql);
        Assert.Contains("ORDER BY", sql);
        Assert.Contains("LIMIT", sql);
        Assert.Contains("OFFSET", sql);
        Assert.Equal(new[] { 2, 3 }, query.ToArray().Select(item => item.Id));
    }

    [Theory]
    [InlineData("case(Id eq 1:Created,true:2026-10-13T00:00:00Z) gt 2026-10-02T12:00:00Z", new[] { 2, 3 })]
    [InlineData("case(Id eq 1:date(Created),true:2026-10-13) eq 2026-10-01", new[] { 1 })]
    [InlineData("case(true:date(Created)) eq 2026-10-02", new[] { 2 })]
    [InlineData("length(case(Id eq 1:null,true:Fallback)) eq 5", new[] { 2 })]
    [InlineData("length(case(Id eq 1:case(true:null),true:Fallback)) eq 7", new[] { 3 })]
    [InlineData("case(cast(null,'Edm.Boolean'):1,true:Id) eq 2", new[] { 2 })]
    public void Case_ComposedFiltersExecuteInSql(string filter, int[] expected)
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using CaseSqliteContext db = new(new DbContextOptionsBuilder<CaseSqliteContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        db.Items.AddRange(
            new CaseSqliteItem { Id = 1, Fallback = "Zulu", Created = new(2026, 10, 1, 8, 30, 0) },
            new CaseSqliteItem { Id = 2, Fallback = "Bravo", Created = new(2026, 10, 2, 8, 30, 0) },
            new CaseSqliteItem { Id = 3, Fallback = "Charlie", Created = new(2026, 10, 3, 8, 30, 0) });
        db.SaveChanges();

        Assert.Equal(expected, ApplyFilter(db, filter).ToArray().Select(item => item.Id).Order());
    }

    [Theory]
    [InlineData("case(Id eq 1:Created,true:2026-10-13T00:00:00Z) gt 2026-10-02T12:00:00Z")]
    [InlineData("case(Id eq 1:date(Created),true:date(Updated)) eq 2026-10-01")]
    [InlineData("case(Id eq 1:time(Created),true:time(Updated)) eq 08:30:00")]
    public void Case_DateResultsTranslateToSqlServer(string filter)
    {
        using CaseSqliteContext db = new(new DbContextOptionsBuilder<CaseSqliteContext>().UseSqlServer("Server=unused").Options);
        Assert.Contains("CASE", ApplyFilter(db, filter).ToQueryString());
    }

    private static IQueryable<CaseSqliteItem> ApplyFilter(CaseSqliteContext db, string filter)
    {
        ODataConventionModelBuilder modelBuilder = new();
        modelBuilder.EntitySet<CaseSqliteItem>("Items");
        ODataQueryContext context = new(modelBuilder.GetEdmModel(), typeof(CaseSqliteItem), null);
        DefaultHttpContext httpContext = new();
        httpContext.Request.QueryString = new("?$filter=" + filter);
        ODataQuerySettings settings = new() { HandleNullPropagation = HandleNullPropagationOption.False, TimeZone = TimeZoneInfo.Utc };
        return (IQueryable<CaseSqliteItem>)new ODataQueryOptions<CaseSqliteItem>(context, httpContext.Request).ApplyTo(db.Items, settings);
    }
}

public class CaseSqliteContext(DbContextOptions<CaseSqliteContext> options) : DbContext(options)
{
    public DbSet<CaseSqliteItem> Items => Set<CaseSqliteItem>();
}

public class CaseSqliteItem
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string Fallback { get; set; }
    public DateTime Created { get; set; }
    public DateTimeOffset Updated { get; set; }
}
