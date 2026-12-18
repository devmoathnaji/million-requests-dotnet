using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Shop.Api.Tests;

[Collection("shop")]
public class ShopTests(PostgresFixture postgres)
{
    // Category 1 holds the products whose number divides by 20. Product 5000 is one of them and sells almost nothing.
    private const int Category = 1;
    private const int QuietProduct = 5000;

    private static async Task<int> EmailsSent(HttpClient http) =>
        (await http.GetFromJsonAsync<JsonElement>("/stats")).GetProperty("emailsSent").GetInt32();

    private static Task<HttpResponseMessage> Order(HttpClient http, int productId = QuietProduct, int quantity = 1, string email = "buyer@example.com") =>
        http.PostAsJsonAsync("/orders", new { productId, quantity, email });

    // The most important test: making the API faster must not change its answers.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Every_fixed_stage_gives_the_same_top_sellers_as_the_slow_version(int stage)
    {
        using var slow = postgres.Start(0);
        using var faster = postgres.Start(stage);

        for (var category = 1; category <= 3; category++)
        {
            var expected = await slow.CreateClient().GetFromJsonAsync<List<TopSeller>>($"/categories/{category}/top");
            var actual = await faster.CreateClient().GetFromJsonAsync<List<TopSeller>>($"/categories/{category}/top");
            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Top_sellers_are_ten_products_of_the_category_best_first(int stage)
    {
        using var api = postgres.Start(stage);

        var top = await api.CreateClient().GetFromJsonAsync<List<TopSeller>>($"/categories/{Category}/top");

        Assert.Equal(10, top!.Count);
        Assert.All(top, t => Assert.Equal(0, t.ProductId % 20));
        Assert.Equal(top.OrderByDescending(t => t.Sold).Select(t => t.Sold), top.Select(t => t.Sold));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_product_is_found_by_its_number_and_an_unknown_number_is_404(int stage)
    {
        using var api = postgres.Start(stage);
        var http = api.CreateClient();

        var product = await http.GetFromJsonAsync<Product>("/products/7");
        Assert.Equal("Product 7", product!.Name);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/products/999999")).StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Before_the_queue_the_answer_comes_after_the_email_is_sent(int stage)
    {
        using var api = postgres.Start(stage);
        var http = api.CreateClient();

        var response = await Order(http);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, await EmailsSent(http));
    }

    [Fact]
    public async Task With_the_queue_the_answer_comes_first_and_the_email_is_sent_later()
    {
        using var api = postgres.Start(3, emailDelayMs: 1500);
        var http = api.CreateClient();

        var response = await Order(http);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(0, await EmailsSent(http));

        for (var i = 0; i < 100 && await EmailsSent(http) == 0; i++) await Task.Delay(100);
        Assert.Equal(1, await EmailsSent(http));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task A_bad_order_is_refused_and_no_email_is_sent(int stage)
    {
        using var api = postgres.Start(stage);
        var http = api.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await Order(http, quantity: 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Order(http, quantity: 101)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Order(http, email: "not-an-email")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Order(http, productId: 999999)).StatusCode);

        await Task.Delay(200);
        Assert.Equal(0, await EmailsSent(http));
    }

    [Fact]
    public async Task Without_cache_a_new_order_shows_in_the_top_sellers_at_once()
    {
        using var api = postgres.Start(1);
        var http = api.CreateClient();
        var before = await http.GetFromJsonAsync<List<TopSeller>>($"/categories/{Category}/top");

        await Order(http, QuietProduct, quantity: 100);
        await Order(http, QuietProduct, quantity: 100);

        var after = await http.GetFromJsonAsync<List<TopSeller>>($"/categories/{Category}/top");
        Assert.DoesNotContain(before!, t => t.ProductId == QuietProduct);
        Assert.Equal(QuietProduct, after![0].ProductId);
    }

    // The price of the cache: for up to 10 seconds the answer is old.
    [Fact]
    public async Task With_cache_the_top_sellers_stay_the_same_for_a_short_time()
    {
        using var api = postgres.Start(2);
        var http = api.CreateClient();
        var before = await http.GetFromJsonAsync<List<TopSeller>>($"/categories/{Category}/top");

        await Order(http, QuietProduct, quantity: 100);
        await Order(http, QuietProduct, quantity: 100);

        var after = await http.GetFromJsonAsync<List<TopSeller>>($"/categories/{Category}/top");
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task The_rate_limit_stops_a_noisy_client_and_not_the_others()
    {
        using var api = postgres.Start(3, reportLimit: 5);
        var http = api.CreateClient();

        async Task<HttpStatusCode> Report(string client)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/reports/sales");
            request.Headers.Add("X-Client", client);
            using var response = await http.SendAsync(request);
            return response.StatusCode;
        }

        var noisy = new List<HttpStatusCode>();
        for (var i = 0; i < 30; i++) noisy.Add(await Report("noisy"));

        Assert.Contains(HttpStatusCode.TooManyRequests, noisy);
        Assert.Contains(HttpStatusCode.OK, noisy);
        Assert.Equal(HttpStatusCode.OK, await Report("polite"));
    }

    [Fact]
    public async Task Without_a_limit_every_report_request_is_served()
    {
        using var api = postgres.Start(3);
        var http = api.CreateClient();

        for (var i = 0; i < 30; i++)
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/reports/sales")).StatusCode);
    }
}
