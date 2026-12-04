using System.Text.Json;
using ShopHub.Api.Assistant;

namespace ShopHub.IntegrationTests;

/// <summary>
/// Stands in for the real model. On the first round it picks one tool from a keyword in the
/// question; once the tool result is back it answers with that result verbatim, so a test can
/// assert on real data that came through the real tool, Contracts call and query.
/// </summary>
internal sealed class ScriptedChatModel : IAssistantChatModel
{
    private static readonly (string Keyword, string Tool, string Arguments)[] Script =
    [
        // Most specific first: the first keyword found in the question wins.
        ("compare customers and guests", "compare_category_purchases", "{}"),
        ("top customers", "get_top_customers", """{"rank_by":"spend","limit":5}"""),
        ("frequent buyers", "get_top_customers", """{"rank_by":"orders","min_orders":2}"""),
        ("customer purchases", "get_customer_purchase_details", """{"email":"ada@example.com"}"""),
        ("segments", "get_customer_segments", "{}"),
        ("guests", "get_guest_order_summary", """{"limit":3}"""),
        ("best sellers", "get_product_sales", """{"rank_by":"units","buyers":"all","limit":5}"""),
        ("guest products", "get_product_sales", """{"buyers":"guest"}"""),
        ("registered per category", "get_top_products_by_category_registered", """{"per_category":2}"""),
        ("guest per category", "get_top_products_by_category_guests", """{"per_category":2,"rank_by":"revenue"}"""),
        ("most purchased per category", "get_top_products_by_category", """{"per_category":2,"rank_by":"units"}"""),
        ("best in one category", "get_top_products_by_category", """{"category":"zzz-no-such-category"}"""),
        ("null dates", "get_sales_by_category", """{"from":null,"to":null}"""),
        ("by category", "get_sales_by_category", "{}"),
        ("status breakdown", "get_order_status_breakdown", """{"from":"2020-01-01"}"""),
        ("bad buyers", "get_product_sales", """{"buyers":"everyone"}"""),
        ("reversed window", "get_top_customers", """{"from":"2026-02-01","to":"2026-01-01"}"""),
        ("overview", "get_store_overview", "{}"),
        ("low stock", "get_low_stock_products", """{"threshold":100000,"limit":5}"""),
        ("products", "search_products", """{"limit":5}"""),
        ("categories", "list_categories", "{}"),
        ("recent orders", "get_recent_orders", """{"limit":5}"""),
        ("order", "get_order_details", """{"order_number":"SH-DOES-NOT-EXIST"}"""),
        ("customer", "find_customer", """{"email":"ada@example.com"}"""),
        ("sales", "get_sales_summary", """{"from":"2026-01-01","to":"2026-01-31"}"""),
        ("bad dates", "get_sales_summary", """{"from":"31/01/2026"}"""),
        ("hidden", "a_tool_that_does_not_exist", "{}"),
    ];

    public string ModelName => "scripted-test-model";

    public Task<ChatModelReply> CompleteAsync(
        IReadOnlyList<ChatMessage> messages,
        IReadOnlyList<AssistantToolDefinition> tools,
        CancellationToken cancellationToken)
    {
        var toolResults = messages.Where(m => m.Role == "tool").Select(m => m.Content).ToList();

        if (toolResults.Count > 0)
        {
            return Task.FromResult(new ChatModelReply(string.Join("\n", toolResults), []));
        }

        var question = messages[^1].Content ?? string.Empty;

        // A model that runs out of output budget mid-answer.
        if (question.Contains("cut short", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new ChatModelReply("- Laptops: Laptop Model 097\n- Audio:", [], Truncated: true));
        }

        foreach (var (keyword, tool, arguments) in Script)
        {
            if (question.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new ChatModelReply(
                    null,
                    [new ChatToolCall($"call_{tool}", tool, arguments)]));
            }
        }

        // No tool needed: echo how many earlier turns arrived, so history handling is observable.
        var earlier = messages.Count(m => m.Role is "user" or "assistant") - 1;
        return Task.FromResult(new ChatModelReply(
            JsonSerializer.Serialize(new { earlierTurns = earlier, toolsOffered = tools.Count }),
            []));
    }
}
