using AiSupport.Api.Domain;

namespace AiSupport.UnitTests.Domain;

public sealed class BusinessTests
{
    [Fact]
    public void New_business_trims_its_name_and_gets_a_version_7_id()
    {
        var business = new Business("  Acme Shoes  ");

        Assert.Equal("Acme Shoes", business.Name);
        Assert.Equal(7, business.Id.Version);
    }

    [Fact]
    public void Version_7_ids_are_ordered_by_millisecond_only()
    {
        // Found by testing: two ids created in the SAME millisecond can sort either way (the rest is random).
        // Ordering holds between different milliseconds, which is what keeps index inserts append-mostly.
        var earlier = Guid.CreateVersion7(new DateTimeOffset(2026, 12, 1, 10, 0, 0, 0, TimeSpan.Zero));
        var later = Guid.CreateVersion7(new DateTimeOffset(2026, 12, 1, 10, 0, 0, 1, TimeSpan.Zero));

        Assert.True(earlier.CompareTo(later) < 0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_name_is_rejected(string? name)
    {
        var ex = Assert.Throws<DomainValidationException>(() => new Business(name!));

        Assert.Equal("Name", ex.Field);
        Assert.Equal("Business name is required.", ex.Message);
    }

    [Theory]
    [InlineData("X")]
    [InlineData("  X  ")]   // 5 characters raw, but only 1 after trimming: DTO validation alone would miss this
    public void Too_short_name_is_rejected_after_trimming(string name)
    {
        var ex = Assert.Throws<DomainValidationException>(() => new Business(name));

        Assert.Equal("Business name must be between 2 and 200 characters.", ex.Message);
    }

    [Fact]
    public void Name_at_the_maximum_length_is_accepted_and_one_more_is_rejected()
    {
        Assert.Equal(Business.NameMaxLength, new Business(new string('a', Business.NameMaxLength)).Name.Length);
        Assert.Throws<DomainValidationException>(() => new Business(new string('a', Business.NameMaxLength + 1)));
    }

    [Fact]
    public void Rename_applies_the_same_rules_and_keeps_the_old_name_on_failure()
    {
        var business = new Business("Original");

        business.Rename("  Renamed ");
        Assert.Equal("Renamed", business.Name);

        Assert.Throws<DomainValidationException>(() => business.Rename(" "));
        Assert.Equal("Renamed", business.Name);
    }
}
