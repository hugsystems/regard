using Regard.Core;

namespace Regard.Core.Tests;

public class MailtoBuilderTests
{
    [Fact]
    public void A_plain_address_gives_a_plain_uri()
    {
        Assert.Equal("mailto:anna.maier@example.org", MailtoBuilder.Build("anna.maier@example.org"));
    }

    [Fact]
    public void Several_recipients_are_comma_separated_and_blank_ones_are_skipped()
    {
        Assert.Equal("mailto:a@example.org,b@example.com", MailtoBuilder.Build(["a@example.org", " ", "b@example.com"]));
    }

    [Fact]
    public void Subject_and_body_are_percent_encoded_as_utf8_and_line_breaks_become_crlf()
    {
        var uri = MailtoBuilder.Build(["a@example.org"], subject: "Angebot Nr. 5 & Müller?", body: "Hallo\nWelt 100%");
        Assert.Equal("mailto:a@example.org?subject=Angebot%20Nr.%205%20%26%20M%C3%BCller%3F&body=Hallo%0D%0AWelt%20100%25", uri);
    }

    [Fact]
    public void A_subject_never_contains_a_line_break()
    {
        var uri = MailtoBuilder.Build(["a@example.org"], subject: "Line one\r\nBcc: x@example.org");
        Assert.DoesNotContain("%0D", uri);
        Assert.DoesNotContain("%0A", uri);
        Assert.Contains("subject=Line%20one%20Bcc%3A%20x%40example.org", uri.Replace("@", "%40"));
    }

    [Fact]
    public void Cc_and_bcc_go_into_the_query()
    {
        var uri = MailtoBuilder.Build(["a@example.org"], cc: ["c@example.org", "d@example.org"], bcc: ["e@example.org"]);
        Assert.Equal("mailto:a@example.org?cc=c@example.org,d@example.org&bcc=e@example.org", uri);
    }

    [Fact]
    public void Special_characters_in_the_local_part_are_encoded_and_the_at_sign_stays()
    {
        Assert.Equal("mailto:o%27brien%2Btag@example.org".Replace("%27", "'").Replace("%2B", "+"), MailtoBuilder.Build("o'brien+tag@example.org"));
        Assert.Equal("mailto:m%C3%BCller@example.org", MailtoBuilder.Build("müller@example.org"));
    }

    [Theory]
    [InlineData("a@example.org\r\nBcc: evil@example.org")]
    [InlineData("a@example.org\nsubject=x")]
    [InlineData("a@example.org,b@example.org")]
    [InlineData("a@example.org;b@example.org")]
    [InlineData("a b@example.org")]
    [InlineData("no-at-sign")]
    [InlineData("two@@example.org")]
    [InlineData("@example.org")]
    [InlineData("a@")]
    [InlineData("a@example.org?cc=evil@example.org")]
    [InlineData("<a@example.org>")]
    public void An_address_that_could_add_a_header_or_a_recipient_is_rejected(string address)
    {
        Assert.False(MailtoBuilder.IsValidAddress(address));
        var ex = Assert.Throws<RegardValidationException>(() => MailtoBuilder.Build(address));
        Assert.Equal("Mail.Error.BadAddress", ex.Key);
    }

    [Fact]
    public void No_recipient_at_all_is_an_error()
    {
        Assert.Equal("Mail.Error.NoAddress", Assert.Throws<RegardValidationException>(() => MailtoBuilder.Build(Array.Empty<string>())).Key);
        Assert.Equal("Mail.Error.NoAddress", Assert.Throws<RegardValidationException>(() => MailtoBuilder.Build("  ")).Key);
    }

    [Fact]
    public void The_error_text_follows_the_language()
    {
        using (Regard.Localization.Loc.Scope("en"))
            Assert.Contains("not a valid email address", Assert.Throws<RegardValidationException>(() => MailtoBuilder.Build("x")).Message);
        using (Regard.Localization.Loc.Scope("de"))
            Assert.Contains("keine gültige E-Mail-Adresse", Assert.Throws<RegardValidationException>(() => MailtoBuilder.Build("x")).Message);
    }
}
