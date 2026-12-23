using System.Net;
using System.Text.RegularExpressions;
using Ardalis.Specification;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb;
using Microsoft.eShopWeb.ApplicationCore.Entities;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Services;
using Microsoft.eShopWeb.ApplicationCore.Specifications;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.Infrastructure.Logging;
using Microsoft.eShopWeb.Web.Interfaces;
using Microsoft.eShopWeb.Web.Services;
using Microsoft.eShopWeb.Web.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using Xunit.Abstractions;
using WebConstants = Microsoft.eShopWeb.Web.Constants;

namespace Coursework.KT567;

[Trait("Work", "5")]
public sealed class TopDown
{
    [Fact, Trait("Stage", "1")]
    public async Task RazorMapsRequestToCatalogStubAndRendersResult()
    {
        var stub = Lab.CatalogStub();
        using var host = Lab.Web(s => Lab.Replace(s, stub));
        using var client = Lab.Client(host);

        var html = await client.GetStringAsync("/?CatalogModel.BrandFilterApplied=2&CatalogModel.TypesFilterApplied=2&pageId=1");

        Assert.Contains("Stub catalog product", html);
        await stub.Received(1).GetCatalogItems(1, WebConstants.ITEMS_PER_PAGE, 2, 2);
    }

    [Fact, Trait("Stage", "1")]
    public async Task RazorPaginationUsesUniqueIds()
    {
        var stub = Lab.CatalogStub();
        using var host = Lab.Web(s => Lab.Replace(s, stub));
        using var client = Lab.Client(host);
        var html = await client.GetStringAsync("/");

        var previous = Regex.Matches(html, "id=\"Previous\"").Count;
        var next = Regex.Matches(html, "id=\"Next\"").Count;
        Assert.True(previous == 1 && next == 1,
            $"Expected unique paginator IDs; Previous={previous}, Next={next}.");
    }

    [Fact, Trait("Stage", "2")]
    public async Task RazorAndRealCatalogServiceReadFromStubRepositories()
    {
        var items = Substitute.For<IRepository<CatalogItem>>();
        items.ListAsync(Arg.Any<ISpecification<CatalogItem>>(), Arg.Any<CancellationToken>())
            .Returns(new List<CatalogItem>
            {
                new(catalogTypeId: 2, catalogBrandId: 2, description: "Fixture",
                    name: "Repository stub product", price: 19.50m, pictureUri: "/fixture.png")
            });
        items.CountAsync(Arg.Any<ISpecification<CatalogItem>>(), Arg.Any<CancellationToken>()).Returns(1);
        var brands = Substitute.For<IRepository<CatalogBrand>>();
        brands.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<CatalogBrand> { new("Fixture brand") });
        var types = Substitute.For<IRepository<CatalogType>>();
        types.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<CatalogType> { new("Fixture type") });
        using var host = Lab.Web(services =>
        {
            Lab.Replace(services, items);
            Lab.Replace(services, brands);
            Lab.Replace(services, types);
        });
        using var client = Lab.Client(host);

        var html = await client.GetStringAsync(Lab.FilteredCatalog);

        Assert.Contains("Repository stub product", html);
        Assert.Contains("Showing 1 of 1 products", html);
        Assert.Contains("Fixture brand", html);
        Assert.Contains("Fixture type", html);
        await items.Received(1).ListAsync(Arg.Any<ISpecification<CatalogItem>>(), Arg.Any<CancellationToken>());
        await items.Received(1).CountAsync(Arg.Any<ISpecification<CatalogItem>>(), Arg.Any<CancellationToken>());
    }

    [Fact, Trait("Stage", "3")]
    public async Task RazorCatalogServiceAndRealDatabaseAgreeOnFilteredProducts()
    {
        using var host = Lab.SqlWeb();
        using var client = Lab.Client(host);
        Lab.AssertFilteredCatalog(await client.GetStringAsync(Lab.FilteredCatalog));
    }
}

[Trait("Work", "6")]
public sealed class BottomUp(ITestOutputHelper output)
{
    [Fact, Trait("Stage", "1")]
    public async Task RepositoryFiltersAndPagesRealSqlRows()
    {
        await using var db = await Lab.OpenCatalog();
        var repository = new EfRepository<CatalogItem>(db);
        var count = await repository.CountAsync(new CatalogFilterSpecification(2, 2));
        var page = await repository.ListAsync(new CatalogFilterPaginatedSpecification(0, 2, 2, 2));

        output.WriteLine($"Count={count}; page rows={page.Count}; Brand=2; Type=2.");
        Assert.Equal(3, count);
        Assert.Equal(2, page.Count);
        Assert.All(page, item => { Assert.Equal(2, item.CatalogBrandId); Assert.Equal(2, item.CatalogTypeId); });
    }

    [Fact, Trait("Stage", "1")]
    public async Task RepositoryPaginationHasStableExplicitOrdering()
    {
        var log = new List<string>();
        await using var db = await Lab.OpenCatalog(log.Add);
        await new EfRepository<CatalogItem>(db).ListAsync(new CatalogFilterPaginatedSpecification(2, 2, null, null));
        var warning = log.FirstOrDefault(line => line.Contains("RowLimitingOperationWithoutOrderByWarning"));
        var query = log.Last(line => line.Contains("OFFSET") && line.Contains("FETCH NEXT"));

        if (warning != null)
            output.WriteLine(warning);
        output.WriteLine(query);
        Assert.Null(warning);
    }

    [Fact, Trait("Stage", "2")]
    public async Task RealServiceMapsSqlProductsAndCountsPages()
    {
        await using var db = await Lab.OpenCatalog();
        var service = new CatalogViewModelService(NullLoggerFactory.Instance, new EfRepository<CatalogItem>(db),
            new EfRepository<CatalogBrand>(db), new EfRepository<CatalogType>(db), new UriComposer(new CatalogSettings()));

        var model = await service.GetCatalogItems(0, 2, 2, 2);

        Assert.Equal(3, model.PaginationInfo!.TotalItems);
        Assert.Equal(2, model.PaginationInfo.TotalPages);
        Assert.Equal(2, model.CatalogItems.Count);
        Assert.Contains(model.Brands!, brand => brand.Text == ".NET");
        Assert.Contains(model.Types!, type => type.Text == "T-Shirt");
        output.WriteLine("View model: total=3, rows=2, pages=2; filter labels .NET and T-Shirt.");
    }

    [Fact, Trait("Stage", "3")]
    public async Task AddingRazorPreservesServiceAndRepositoryResult()
    {
        using var host = Lab.SqlWeb();
        using var client = Lab.Client(host);
        Lab.AssertFilteredCatalog(await client.GetStringAsync(Lab.FilteredCatalog));
    }
}

[Trait("Work", "7")]
public sealed class Hybrid
{
    [Fact, Trait("Stage", "1")]
    public async Task UpperBranchRendersEmptyCatalogFromStub()
    {
        var stub = Substitute.For<ICatalogViewModelService>();
        stub.GetCatalogItems(0, WebConstants.ITEMS_PER_PAGE, 999, 999)
            .Returns(new CatalogIndexViewModel());
        using var host = Lab.Web(s => Lab.Replace(s, stub));
        using var client = Lab.Client(host);

        var html = await client.GetStringAsync(Lab.EmptyCatalog);

        Assert.Contains("THERE ARE NO RESULTS THAT MATCH YOUR SEARCH", html);
        await stub.Received(1).GetCatalogItems(0, WebConstants.ITEMS_PER_PAGE, 999, 999);
    }

    [Fact, Trait("Stage", "2")]
    public async Task LowerBranchPersistsBasketAndReloadsItInNewSqlContext()
    {
        var buyer = Guid.NewGuid().ToString();
        await using (var db = await Lab.OpenCatalog())
        {
            var item = await new EfRepository<CatalogItem>(db).GetByIdAsync(1);
            Assert.NotNull(item);
            var service = new BasketService(new EfRepository<Basket>(db),
                new LoggerAdapter<BasketService>(NullLoggerFactory.Instance));
            await service.AddItemToBasket(buyer, item.Id, item.Price, 2);
        }

        await using var readDb = await Lab.OpenCatalog();
        var basket = await new EfRepository<Basket>(readDb).FirstOrDefaultAsync(new BasketWithItemsSpecification(buyer));
        Assert.NotNull(basket);
        var line = Assert.Single(basket.Items);
        Assert.Equal(1, line.CatalogItemId);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(39.00m, line.UnitPrice * line.Quantity);
    }

    [Fact, Trait("Stage", "3")]
    public async Task CombinedBranchesAddCatalogProductAndDisplayPersistedBasket()
    {
        using var host = Lab.SqlWeb();
        using var client = Lab.Client(host);
        var storefront = await client.GetStringAsync(Lab.FilteredCatalog);
        Lab.AssertFilteredCatalog(storefront);
        var token = Lab.FormToken(storefront);

        using var posted = await client.PostAsync("/Basket", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["id"] = "1",
            ["__RequestVerificationToken"] = token
        }));

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        var basketHtml = await client.GetStringAsync(posted.Headers.Location!);
        Assert.Contains(".NET Bot Black Sweatshirt", basketHtml);
        Assert.Matches("19[.,]50", basketHtml);
    }

    [Fact, Trait("Stage", "3")]
    public async Task CombinedBranchesRenderEmptyFilterAndKeepBasketEmpty()
    {
        using var host = Lab.SqlWeb();
        using var client = Lab.Client(host);

        var html = await client.GetStringAsync(Lab.EmptyCatalog);
        var basket = await client.GetStringAsync("/Basket");

        Assert.Contains("THERE ARE NO RESULTS THAT MATCH YOUR SEARCH", html);
        Assert.DoesNotContain("ADD TO BASKET", html);
        Assert.Contains("Basket is empty.", basket);
    }
}

internal static class Lab
{
    internal const string FilteredCatalog = "/?CatalogModel.BrandFilterApplied=2&CatalogModel.TypesFilterApplied=2";
    internal const string EmptyCatalog = "/?CatalogModel.BrandFilterApplied=999&CatalogModel.TypesFilterApplied=999";

    internal static void AssertFilteredCatalog(string html)
    {
        Assert.Contains("Showing 3 of 3 products", html);
        Assert.Contains(".NET Bot Black Sweatshirt", html);
        Assert.Contains(".NET Foundation Sweatshirt", html);
        Assert.Contains(".NET Blue Sweatshirt", html);
        Assert.DoesNotContain("Prism White T-Shirt", html);
    }

    internal static WebApplicationFactory<IBasketViewModelService> Web(Action<IServiceCollection> configure) =>
        new WebApplicationFactory<IBasketViewModelService>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("UseOnlyInMemoryDatabase", "true");
            builder.ConfigureTestServices(configure);
        });

    internal static WebApplicationFactory<IBasketViewModelService> SqlWeb() =>
        new WebApplicationFactory<IBasketViewModelService>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("UseOnlyInMemoryDatabase", "false");
            builder.UseSetting("ConnectionStrings:CatalogConnection", Connection("KT567Catalog"));
            builder.UseSetting("ConnectionStrings:IdentityConnection", Connection("KT567Identity"));
        });

    internal static HttpClient Client(WebApplicationFactory<IBasketViewModelService> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

    internal static void Replace<T>(IServiceCollection services, T dependency) where T : class
    {
        services.RemoveAll<T>();
        services.AddSingleton(dependency);
    }

    internal static ICatalogViewModelService CatalogStub()
    {
        var stub = Substitute.For<ICatalogViewModelService>();
        stub.GetCatalogItems(Arg.Any<int>(), WebConstants.ITEMS_PER_PAGE, Arg.Any<int?>(), Arg.Any<int?>())
            .Returns(new CatalogIndexViewModel
            {
                CatalogItems = [new CatalogItemViewModel { Id = 42, Name = "Stub catalog product", PictureUri = "/fixture.png", Price = 19.50m }],
                PaginationInfo = new PaginationInfoViewModel { TotalItems = 11, ItemsPerPage = 1, TotalPages = 2 }
            });
        return stub;
    }

    internal static async Task<CatalogContext> OpenCatalog(Action<string>? log = null)
    {
        var options = new DbContextOptionsBuilder<CatalogContext>().UseSqlServer(Connection("KT567Catalog"));
        if (log != null)
            options.LogTo(log);
        var db = new CatalogContext(options.Options);
        try
        {
            await CatalogContextSeed.SeedAsync(db, NullLogger.Instance);
            return db;
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    internal static string FormToken(string html) => WebUtility.HtmlDecode(
        Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);

    private static string Connection(string database)
    {
        var baseConnection = Environment.GetEnvironmentVariable("KT567_SQL");
        if (string.IsNullOrWhiteSpace(baseConnection))
            throw new InvalidOperationException("Set KT567_SQL to a local test SQL Server connection string.");
        return new SqlConnectionStringBuilder(baseConnection) { InitialCatalog = database }.ConnectionString;
    }
}
