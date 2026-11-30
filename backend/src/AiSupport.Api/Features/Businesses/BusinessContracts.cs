using System.ComponentModel.DataAnnotations;
using AiSupport.Api.Data.Configurations;

namespace AiSupport.Api.Features.Businesses;

public sealed record BusinessResponse(Guid Id, string Name, DateTimeOffset CreatedAtUtc);

// Note what's NOT here: a business id. The business being updated is always the caller's own,
// taken from the token (tenant filter), so a client can't even ask to update someone else's.
public sealed record UpdateBusinessRequest(
    [Required, StringLength(BusinessConfiguration.NameMaxLength, MinimumLength = 2)] string Name);
