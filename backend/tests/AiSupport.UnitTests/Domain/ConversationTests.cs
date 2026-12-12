using AiSupport.Api.Domain;

namespace AiSupport.UnitTests.Domain;

public sealed class ConversationTests
{
    private static readonly Guid AssistantId = Guid.CreateVersion7();

    [Fact]
    public void Starting_gives_a_secret_token_that_only_its_hash_is_kept_of()
    {
        var (conversation, token) = Conversation.Start(AssistantId, "Where is my order?");

        Assert.Equal(43, token.Length);   // 32 random bytes, base64url without padding
        Assert.DoesNotContain(token, conversation.AccessTokenHash);
        Assert.Equal(64, conversation.AccessTokenHash.Length);
        Assert.True(conversation.HasAccessToken(token));
        Assert.False(conversation.HasAccessToken(token[..^1] + (token[^1] == 'A' ? 'B' : 'A')));
        Assert.False(conversation.HasAccessToken(null));
        Assert.False(conversation.HasAccessToken(""));
        Assert.NotEqual(token, Conversation.Start(AssistantId, "Hi").AccessToken);
    }

    [Fact]
    public void New_conversation_is_open_with_a_flattened_preview()
    {
        var (conversation, _) = Conversation.Start(AssistantId, "  Where is\n\nmy   order? ");

        Assert.Equal(ConversationStatus.Open, conversation.Status);
        Assert.Equal("Where is my order?", conversation.Preview);
        Assert.Equal(0, conversation.MessageCount);
        Assert.Null(conversation.StatusChangedAtUtc);
        Assert.Equal(Guid.Empty, conversation.BusinessId);   // stamped by AppDbContext
    }

    [Fact]
    public void Long_previews_are_shortened()
    {
        var (conversation, _) = Conversation.Start(AssistantId, new string('x', 500));

        Assert.Equal(Conversation.PreviewMaxLength, conversation.Preview.Length);
        Assert.EndsWith("…", conversation.Preview);
    }

    [Fact]
    public void Messages_get_consecutive_sequence_numbers()
    {
        var (conversation, _) = Conversation.Start(AssistantId, "Hi");
        var source = new MessageSource(1, Guid.NewGuid(), "faq.txt", 0, 0.8f);

        var first = conversation.AddCustomerMessage("Hi");
        var reply = conversation.AddAssistantMessage("  Hello! [1] ", MessageOutcome.Completed, [source]);
        var second = conversation.AddCustomerMessage("Thanks");

        Assert.Equal([0, 1, 2], new[] { first.Sequence, reply.Sequence, second.Sequence });
        Assert.All(new[] { first, reply, second }, m => Assert.Equal(conversation.Id, m.ConversationId));
        Assert.Equal(3, conversation.MessageCount);
        Assert.Equal(MessageRole.Assistant, reply.Role);
        Assert.Equal("Hello! [1]", reply.Content);
        Assert.Equal(MessageOutcome.Completed, reply.Outcome);
        Assert.Equal([source], reply.Sources);
        Assert.Null(first.Outcome);
        Assert.Equal(second.CreatedAtUtc, conversation.LastMessageAtUtc);
    }

    [Fact]
    public void Empty_customer_messages_are_rejected_but_empty_replies_are_kept()
    {
        var (conversation, _) = Conversation.Start(AssistantId, "Hi");

        Assert.Throws<DomainValidationException>(() => conversation.AddCustomerMessage("   "));
        var stopped = conversation.AddAssistantMessage("", MessageOutcome.Stopped, []);   // Stop before any text

        Assert.Equal("", stopped.Content);
        Assert.Equal(1, conversation.MessageCount);
    }

    [Fact]
    public void A_full_conversation_takes_no_more_customer_messages()
    {
        var (conversation, _) = Conversation.Start(AssistantId, "Hi");
        for (var i = 0; i < Conversation.MaxMessages; i++)
            conversation.AddAssistantMessage("x", MessageOutcome.Completed, []);

        Assert.True(conversation.IsFull);
        Assert.Throws<DomainValidationException>(() => conversation.AddCustomerMessage("One more"));
    }

    [Fact]
    public void Status_changes_are_timestamped_and_repeating_one_is_a_no_op()
    {
        var (conversation, _) = Conversation.Start(AssistantId, "Hi");

        conversation.ChangeStatus(ConversationStatus.Escalated);
        var changedAt = conversation.StatusChangedAtUtc;
        conversation.ChangeStatus(ConversationStatus.Escalated);

        Assert.Equal(ConversationStatus.Escalated, conversation.Status);
        Assert.NotNull(changedAt);
        Assert.Equal(changedAt, conversation.StatusChangedAtUtc);
        Assert.Throws<DomainValidationException>(() => conversation.ChangeStatus((ConversationStatus)42));
    }

    [Fact]
    public void A_customer_writing_again_reopens_a_resolved_conversation_but_not_an_escalated_one()
    {
        var (resolved, _) = Conversation.Start(AssistantId, "Hi");
        resolved.ChangeStatus(ConversationStatus.Resolved);
        var (escalated, _) = Conversation.Start(AssistantId, "Hi");
        escalated.ChangeStatus(ConversationStatus.Escalated);

        resolved.AddCustomerMessage("Actually, one more thing");
        escalated.AddCustomerMessage("Hello?");

        Assert.Equal(ConversationStatus.Open, resolved.Status);
        Assert.Equal(ConversationStatus.Escalated, escalated.Status);   // still needs a human
    }
}
