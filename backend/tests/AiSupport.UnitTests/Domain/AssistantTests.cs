using AiSupport.Api.Domain;

namespace AiSupport.UnitTests.Domain;

public sealed class AssistantTests
{
    private static Assistant Valid(string name = "Returns Helper", string? description = "Handles returns") =>
        new(name, description, "Hi! How can I help?", "You help with returns. Be brief.");

    [Fact]
    public void New_assistant_is_a_trimmed_draft_with_a_url_safe_public_key()
    {
        var assistant = new Assistant("  Returns Helper ", "  Internal note ", " Hi! ", " Be brief. ");

        Assert.Equal("Returns Helper", assistant.Name);
        Assert.Equal("Internal note", assistant.Description);
        Assert.Equal("Hi!", assistant.WelcomeMessage);
        Assert.Equal("Be brief.", assistant.SystemInstructions);
        Assert.False(assistant.IsActive);
        Assert.Equal(Guid.Empty, assistant.BusinessId);   // stamped later by AppDbContext, never by callers
        Assert.Equal(Assistant.PublicKeyLength, assistant.PublicKey.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", assistant.PublicKey);
    }

    [Fact]
    public void Public_keys_do_not_repeat()
    {
        var keys = Enumerable.Range(0, 10_000).Select(_ => Valid().PublicKey).ToHashSet();

        Assert.Equal(10_000, keys.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    public void Blank_description_is_stored_as_null(string? description)
    {
        Assert.Null(Valid(description: description).Description);
    }

    [Theory]
    [InlineData("Name", "", "Name is required.")]
    [InlineData("Name", " A ", "Name must be between 2 and 100 characters.")]
    [InlineData("WelcomeMessage", "  ", "Welcome message is required.")]
    [InlineData("SystemInstructions", "", "System prompt is required.")]
    public void Invalid_required_text_is_rejected_with_field_and_message(string field, string value, string message)
    {
        var ex = Assert.Throws<DomainValidationException>(() => field switch
        {
            "Name" => new Assistant(value, null, "Hi", "Rules"),
            "WelcomeMessage" => new Assistant("Valid", null, value, "Rules"),
            _ => new Assistant("Valid", null, "Hi", value),
        });

        Assert.Equal(field, ex.Field);
        Assert.Equal(message, ex.Message);
    }

    [Fact]
    public void Each_text_field_enforces_its_maximum_length()
    {
        string TooLong(int max) => new('x', max + 1);

        Assert.Equal("Name", Assert.Throws<DomainValidationException>(
            () => new Assistant(TooLong(Assistant.NameMaxLength), null, "Hi", "Rules")).Field);
        Assert.Equal("Description", Assert.Throws<DomainValidationException>(
            () => new Assistant("Valid", TooLong(Assistant.DescriptionMaxLength), "Hi", "Rules")).Field);
        Assert.Equal("WelcomeMessage", Assert.Throws<DomainValidationException>(
            () => new Assistant("Valid", null, TooLong(Assistant.WelcomeMessageMaxLength), "Rules")).Field);
        Assert.Equal("SystemInstructions", Assert.Throws<DomainValidationException>(
            () => new Assistant("Valid", null, "Hi", TooLong(Assistant.SystemInstructionsMaxLength))).Field);
    }

    [Fact]
    public void Update_changes_fields_and_timestamp_but_keeps_identity_and_public_key()
    {
        var assistant = Valid();
        var (id, key, created, updated) = (assistant.Id, assistant.PublicKey, assistant.CreatedAtUtc, assistant.UpdatedAtUtc);
        Thread.Sleep(5);   // make sure the clock moves

        assistant.Update("Exchanges", null, "Hello", "New rules", isActive: true);

        Assert.Equal("Exchanges", assistant.Name);
        Assert.True(assistant.IsActive);
        Assert.Equal(id, assistant.Id);
        Assert.Equal(key, assistant.PublicKey);
        Assert.Equal(created, assistant.CreatedAtUtc);
        Assert.True(assistant.UpdatedAtUtc > updated);
    }

    [Fact]
    public void Failed_update_leaves_the_assistant_unchanged()
    {
        var assistant = Valid();

        // Name is valid, instructions are not: NOTHING may change (validate everything, then assign).
        Assert.Throws<DomainValidationException>(() =>
            assistant.Update("Changed Name", "Changed", "Changed", "   ", isActive: true));

        Assert.Equal("Returns Helper", assistant.Name);
        Assert.Equal("Handles returns", assistant.Description);
        Assert.False(assistant.IsActive);
    }
}
