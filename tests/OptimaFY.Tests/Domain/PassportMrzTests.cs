using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Identity;
using Xunit;

namespace OptimaFY.Tests.Domain;

/// <summary>
/// The parser is the only thing standing between a photograph of a passport and the identity a case is opened
/// with, so these pin every layout (TD1/TD2/TD3) and the refusals: a line that is not a zone, a check digit that
/// does not add up, and a date that is not on the calendar all fail instead of producing a plausible guess.
/// </summary>
public sealed class PassportMrzTests
{
    private const string Td3Line1 = "P<UTOERIKSSON<<ANNA<MARIA<<<<<<<<<<<<<<<<<<<";
    private const string Td3Line2 = "L898902C36UTO7408122F1204159ZE184226B<<<<<10";
    private const string Td1Line1 = "I<UTOD231458907<<<<<<<<<<<<<<<";
    private const string Td1Line2 = "7408122F1204159UTO<<<<<<<<<<<6";
    private const string Td1Line3 = "ERIKSSON<<ANNA<MARIA<<<<<<<<<<";
    private const string Td2Line1 = "I<UTOERIKSSON<<ANNA<MARIA<<<<<<<<<<<";
    private const string Td2Line2 = "D231458907UTO7408122F1204159<<<<<<<6";

    [Fact]
    public void A_TD3_passport_zone_yields_every_field()
    {
        var result = PassportMrz.Parse($"{Td3Line1}\n{Td3Line2}");

        Assert.True(result.IsSuccess, result.Error?.Message);

        var data = result.Value;

        Assert.Equal(MrzFormat.Td3, data.Format);
        Assert.Equal("L898902C3", data.DocumentNumber);
        Assert.Equal("ZE184226B", data.PersonalNumber);
        Assert.Equal("UTO", data.Nationality);
        Assert.Equal(new DateOnly(1974, 8, 12), data.DateOfBirth);
        Assert.Equal("F", data.Sex);
        Assert.Equal(new DateOnly(2012, 4, 15), data.ExpiryDate);
        Assert.Equal("ERIKSSON", data.Surname);
        Assert.Equal("ANNA MARIA", data.GivenNames);
        Assert.Equal("ANNA MARIA ERIKSSON", data.FullName);
        Assert.True(data.CheckDigitsValid);
        Assert.Empty(data.FailedCheckDigits);
        Assert.Equal(2, data.Lines.Count);
    }

    [Fact]
    public void A_TD1_identity_card_zone_is_read_from_three_lines()
    {
        var result = PassportMrz.Parse($"{Td1Line1}\n{Td1Line2}\n{Td1Line3}");

        Assert.True(result.IsSuccess, result.Error?.Message);

        var data = result.Value;

        Assert.Equal(MrzFormat.Td1, data.Format);
        Assert.Equal("D23145890", data.DocumentNumber);
        Assert.Equal("UTO", data.Nationality);
        Assert.Equal(new DateOnly(1974, 8, 12), data.DateOfBirth);
        Assert.Equal("F", data.Sex);
        Assert.Equal(new DateOnly(2012, 4, 15), data.ExpiryDate);
        Assert.Equal("ERIKSSON", data.Surname);
        Assert.Equal("ANNA MARIA", data.GivenNames);
        Assert.Equal(3, data.Lines.Count);
    }

    [Fact]
    public void A_TD2_identity_card_zone_is_read_from_two_36_character_lines()
    {
        var result = PassportMrz.Parse($"{Td2Line1}\n{Td2Line2}");

        Assert.True(result.IsSuccess, result.Error?.Message);

        var data = result.Value;

        Assert.Equal(MrzFormat.Td2, data.Format);
        Assert.Equal("D23145890", data.DocumentNumber);
        Assert.Equal("UTO", data.Nationality);
        Assert.Equal(new DateOnly(1974, 8, 12), data.DateOfBirth);
        Assert.Equal("F", data.Sex);
        Assert.Equal(new DateOnly(2012, 4, 15), data.ExpiryDate);
        Assert.Equal("ERIKSSON", data.Surname);
        Assert.Equal("ANNA MARIA", data.GivenNames);
    }

    [Fact]
    public void Ocr_noise_lower_case_and_inside_spaces_are_normalised_away()
    {
        var noisy = $"{Td3Line1.ToLowerInvariant()}\r\n  {Td3Line2[..20]} {Td3Line2[20..]}  \r\n";

        var result = PassportMrz.Parse(noisy);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal("L898902C3", result.Value.DocumentNumber);
    }

    [Fact]
    public void A_zone_welded_onto_one_line_is_chunked_at_its_own_length()
    {
        var result = PassportMrz.Parse(Td2Line1 + Td2Line2);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(MrzFormat.Td2, result.Value.Format);
        Assert.Equal(2, result.Value.Lines.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a passport at all")]
    [InlineData("P<UTOERIKSSON<<ANNA<MARIA")]
    public void Text_without_a_recognisable_zone_is_mrz_unreadable(string? text)
    {
        var result = PassportMrz.Parse(text);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.MrzUnreadable, result.Error!.Code);
    }

    [Fact]
    public void A_first_line_that_is_not_a_passport_is_mrz_invalid()
    {
        var wrongClass = "I<" + Td3Line1[2..];

        var result = PassportMrz.Parse($"{wrongClass}\n{Td3Line2}");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.MrzInvalid, result.Error!.Code);
    }

    [Fact]
    public void A_tampered_document_number_check_digit_is_mrz_invalid_and_names_the_field()
    {
        var tampered = Td3Line2[..9] + "0" + Td3Line2[10..];

        var result = PassportMrz.Parse($"{Td3Line1}\n{tampered}");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.MrzInvalid, result.Error!.Code);
        Assert.Contains("documentNumber", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tampered_date_check_digit_is_mrz_invalid_and_names_the_field()
    {
        var tampered = Td3Line2[..19] + "0" + Td3Line2[20..];

        var result = PassportMrz.Parse($"{Td3Line1}\n{tampered}");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.MrzInvalid, result.Error!.Code);
        Assert.Contains("dateOfBirth", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_date_that_is_not_on_the_calendar_is_mrz_invalid()
    {
        var tampered = Td3Line2[..13] + "741312" + Td3Line2[19..];

        var result = PassportMrz.Parse($"{Td3Line1}\n{tampered}");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.MrzInvalid, result.Error!.Code);
        Assert.Contains("calendar date", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_expired_document_says_so_against_the_given_day()
    {
        var data = PassportMrz.Parse($"{Td3Line1}\n{Td3Line2}").Value;

        Assert.True(data.IsExpired(new DateOnly(2026, 4, 1)));
        Assert.False(data.IsExpired(new DateOnly(2012, 4, 14)));
    }

    [Fact]
    public void The_icao_7_3_1_weighting_produces_the_documented_check_digits()
    {
        Assert.Equal(6, PassportMrz.CheckDigit("L898902C3"));
        Assert.Equal(2, PassportMrz.CheckDigit("740812"));
        Assert.Equal(9, PassportMrz.CheckDigit("120415"));
        Assert.Equal(0, PassportMrz.CheckDigit("<<<<<<<"));
    }

    [Fact]
    public void A_future_expiry_and_male_sex_are_read_from_a_zone_built_with_the_check_digit_helper()
    {
        const string doc = "X1234567<";
        const string dob = "900101";
        const string expiry = "350101";
        const string personal = "<<<<<<<<<<<<<<";

        var line2 = doc + PassportMrz.CheckDigit(doc)
            + "SAU" + dob + PassportMrz.CheckDigit(dob) + "M"
            + expiry + PassportMrz.CheckDigit(expiry)
            + personal + PassportMrz.CheckDigit(personal);

        line2 += PassportMrz.CheckDigit(line2[..10] + line2[13..20] + line2[21..43]);

        var result = PassportMrz.Parse($"P<SAUAHMED<<YOUSSEF<<<<<<<<<<<<<<<<<<<<<<<<<\n{line2}");

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(new DateOnly(2035, 1, 1), result.Value.ExpiryDate);
        Assert.Equal(new DateOnly(1990, 1, 1), result.Value.DateOfBirth);
        Assert.Equal("M", result.Value.Sex);
        Assert.Null(result.Value.PersonalNumber);
        Assert.False(result.Value.IsExpired(new DateOnly(2026, 4, 1)));
        Assert.Equal("YOUSSEF", result.Value.GivenNames);
        Assert.Equal("AHMED", result.Value.Surname);
    }
}
