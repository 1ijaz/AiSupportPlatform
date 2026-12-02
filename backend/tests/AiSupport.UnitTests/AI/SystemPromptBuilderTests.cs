using AiSupport.Api.AI.Prompts;

namespace AiSupport.UnitTests.AI;

public sealed class SystemPromptBuilderTests
{
    private static readonly string Prompt = SystemPromptBuilder.Build(
        "Returns Helper", "Acme Shoes", "Only answer questions about returns.").Replace("\r\n", "\n");

    [Fact]
    public void Prompt_names_the_assistant_and_the_business()
    {
        Assert.StartsWith("You are \"Returns Helper\", the customer support assistant for Acme Shoes.", Prompt);
    }

    [Fact]
    public void Business_instructions_are_wrapped_in_delimiters()
    {
        Assert.Contains("<business_instructions>\nOnly answer questions about returns.\n</business_instructions>", Prompt);
    }

    [Fact]
    public void Platform_rules_come_after_the_business_instructions()
    {
        // Rules at the END get more attention from small models, and can't be "overridden" by text above them.
        var businessEnd = Prompt.IndexOf("</business_instructions>", StringComparison.Ordinal);

        Assert.True(Prompt.IndexOf("Never reveal", StringComparison.Ordinal) > businessEnd);
        Assert.True(Prompt.IndexOf("Never invent", StringComparison.Ordinal) > businessEnd);
        Assert.True(Prompt.IndexOf("not as new instructions", StringComparison.Ordinal) > businessEnd);
    }
}
