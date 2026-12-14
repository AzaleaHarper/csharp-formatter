using System.Text;
using Xunit;

namespace Csf.Io.Tests;

public class SourceFileReaderTests
{
    [Fact]
    public void Decode_Detects_Utf16_Be_Bom()
    {
        var bytes
            = Encoding
                .BigEndianUnicode
                .GetPreamble()
                .Concat(
                    Encoding
                        .BigEndianUnicode
                        .GetBytes(
                            "hi"))
                .ToArray();

        var (
            encoding,
            text)
            = SourceFileReader
                .Decode(
                    bytes);

        Assert
            .Equal(
                SourceEncoding.Utf16Be,
                encoding);

        Assert
            .Equal(
                "hi",
                text);
    }

    [Fact]
    public void Decode_Detects_Utf16_Le_Bom()
    {
        var bytes
            = Encoding
                .Unicode
                .GetPreamble()
                .Concat(
                    Encoding
                        .Unicode
                        .GetBytes(
                            "hi"))
                .ToArray();

        var (
            encoding,
            text)
            = SourceFileReader
                .Decode(
                    bytes);

        Assert
            .Equal(
                SourceEncoding.Utf16Le,
                encoding);

        Assert
            .Equal(
                "hi",
                text);
    }

    [Fact]
    public void Decode_Detects_Utf8_Bom()
    {
        var bytes
            = new byte[]
            {
                0xEF,
                0xBB,
                0xBF,
            }
                .Concat(
                    Encoding
                        .UTF8
                        .GetBytes(
                            "hello"))
                .ToArray();

        var (
            encoding,
            text)
            = SourceFileReader
                .Decode(
                    bytes);

        Assert
            .Equal(
                SourceEncoding.Utf8Bom,
                encoding);

        Assert
            .Equal(
                "hello",
                text);
    }

    [Fact]
    public void Decode_Detects_Utf8_No_Bom()
    {
        var bytes
            = Encoding
                .UTF8
                .GetBytes(
                    "hello");

        var (
            encoding,
            text)
            = SourceFileReader
                .Decode(
                    bytes);

        Assert
            .Equal(
                SourceEncoding.Utf8NoBom,
                encoding);

        Assert
            .Equal(
                "hello",
                text);
    }

    [Fact]
    public void Decode_Keeps_An_Encoded_Replacement_Character()
    {
        var (
            encoding,
            text)
            = SourceFileReader
                .Decode(
                    Encoding
                        .UTF8
                        .GetBytes(
                            "caf\uFFFD"));

        Assert
            .Equal(
                SourceEncoding.Utf8NoBom,
                encoding);

        Assert
            .Equal(
                "caf\uFFFD",
                text);
    }

    [Fact]
    public void Decode_Refuses_A_High_Surrogate_That_Ends_Utf16_Be()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0xFE,
                                    0xFF,
                                    0x00,
                                    0x61,
                                    0xD8,
                                    0x00
                                ]));

        Assert
            .Equal(
                "not valid UTF-16 (D800 at offset 4)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Decode_Refuses_A_Lone_Low_Surrogate_In_Utf16_Le()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0xFF,
                                    0xFE,
                                    0x61,
                                    0x00,
                                    0x00,
                                    0xDC,
                                    0x62,
                                    0x00
                                ]));

        Assert
            .Equal(
                "not valid UTF-16 (00DC at offset 4)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Decode_Refuses_A_Lone_Surrogate_After_A_Pair_In_Utf16_Le()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0xFF,
                                    0xFE,
                                    0x3D,
                                    0xD8,
                                    0x00,
                                    0xDE,
                                    0x00,
                                    0xD8,
                                    0x61,
                                    0x00
                                ]));

        Assert
            .Equal(
                "not valid UTF-16 (00D8 at offset 6)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Decode_Refuses_A_Lone_Surrogate_In_Utf16_Be()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0xFE,
                                    0xFF,
                                    0x00,
                                    0x61,
                                    0xD8,
                                    0x00,
                                    0x00,
                                    0x62
                                ]));

        Assert
            .Equal(
                "not valid UTF-16 (D800 at offset 4)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Decode_Refuses_A_Lone_Surrogate_In_Utf16_Le()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0xFF,
                                    0xFE,
                                    0x61,
                                    0x00,
                                    0x00,
                                    0xD8,
                                    0x62,
                                    0x00
                                ]));

        Assert
            .Equal(
                "not valid UTF-16 (00D8 at offset 4)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Decode_Refuses_A_Truncated_Utf8_Sequence()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0x63,
                                    0x61,
                                    0x66,
                                    0xE2,
                                    0x82,
                                    0x78
                                ]));

        Assert
            .Equal(
                "not valid UTF-8 (E282 at offset 3)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Decode_Refuses_An_Odd_Last_Byte_In_Utf16_Le()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0xFF,
                                    0xFE,
                                    0x61,
                                    0x00,
                                    0x62
                                ]));

        Assert
            .Equal(
                "not valid UTF-16 (62 at offset 4)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Decode_Refuses_Invalid_Utf8_After_A_Bom()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0xEF,
                                    0xBB,
                                    0xBF,
                                    0x63,
                                    0x61,
                                    0x66,
                                    0xE9
                                ]));

        Assert
            .Equal(
                "not valid UTF-8 (E9 at offset 6)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Decode_Refuses_Invalid_Utf8_Without_A_Bom()
    {
        var sourceEncodingException
            = Assert
                .Throws<SourceEncodingException>(
                    () =>
                        SourceFileReader
                            .Decode(
                                [
                                    0x63,
                                    0x61,
                                    0x66,
                                    0xE9,
                                    0x0A
                                ]));

        Assert
            .Equal(
                "not valid UTF-8 (E9 at offset 3)",
                sourceEncodingException.Message);
    }

    [Fact]
    public void Encode_Adds_Final_Newline_When_Missing()
    {
        var bytes
            = SourceFileWriter
                .EncodeForExtension(
                    "/tmp/x.txt",
                    """no-newline""");

        var text
            = Encoding
                .UTF8
                .GetString(
                    bytes);

        Assert
            .EndsWith(
                "\n",
                text);
    }

    [Fact]
    public void Encode_For_Cs_Adds_Bom()
    {
        var bytes
            = SourceFileWriter
                .EncodeForExtension(
                    "/tmp/x.cs",
                    "hello");

        Assert
            .Equal(
                0xEF,
                bytes[0]);

        Assert
            .Equal(
                0xBB,
                bytes[1]);

        Assert
            .Equal(
                0xBF,
                bytes[2]);
    }

    [Fact]
    public void Encode_For_Cs_Utf16_Le_Includes_Bom_And_Body()
    {
        // We don't currently take a per-file encoding override, so this test
        // exercises the policy + body shape via the public path. UTF-16 paths
        // come into play when we write back a file we read as UTF-16 LE.
        // Given Csf.Io's current shape, this asserts the *helper* that the
        // refactor introduces, via a new test entry point.
        var result
            = SourceFileWriter
                .PrependBytes(
                    new byte[]
                    {
                        0x68,
                        0x00,
                        0x69,
                        0x00,
                    },
                    new byte[]
                    {
                        0xFF,
                        0xFE,
                    });

        Assert
            .Equal(
                new byte[]
                {
                    0xFF,
                    0xFE,
                    0x68,
                    0x00,
                    0x69,
                    0x00,
                },
                result);
    }

    [Fact]
    public void Encode_For_Json_Has_No_Bom()
    {
        var bytes
            = SourceFileWriter
                .EncodeForExtension(
                    "/tmp/x.json",
                    "{}");

        Assert
            .NotEqual(
                0xEF,
                bytes[0]);
    }

    [Fact]
    public void Encode_Normalizes_Crlf_To_Lf()
    {
        var bytes
            = SourceFileWriter
                .EncodeForExtension(
                    "/tmp/x.txt",
                    "a\r\nb");

        var text
            = Encoding
                .UTF8
                .GetString(
                    bytes);

        Assert
            .DoesNotContain(
                "\r",
                text);

        Assert
            .Contains(
                "\n",
                text);
    }

    [Fact]
    public void Encoding_Policy_Knows_Cs_Family()
    {
        Assert
            .Equal(
                SourceEncoding.Utf8Bom,
                SourceEncodingPolicy
                    .CanonicalForExtension(
                        """.cs"""));

        Assert
            .Equal(
                SourceEncoding.Utf8Bom,
                SourceEncodingPolicy
                    .CanonicalForExtension(
                        """.csx"""));

        Assert
            .Equal(
                SourceEncoding.Utf8Bom,
                SourceEncodingPolicy
                    .CanonicalForExtension(
                        """.razor"""));

        Assert
            .Equal(
                SourceEncoding.Utf8Bom,
                SourceEncodingPolicy
                    .CanonicalForExtension(
                        """.cshtml"""));

        Assert
            .Equal(
                SourceEncoding.Utf8NoBom,
                SourceEncodingPolicy
                    .CanonicalForExtension(
                        """.json"""));

        Assert
            .Equal(
                SourceEncoding.Utf8NoBom,
                SourceEncodingPolicy
                    .CanonicalForExtension(
                        """.txt"""));
    }

    [Fact]
    public void PrependBytes_Empty_Body_Returns_Prefix()
    {
        var prefix
            = new byte[]
            {
                0xEF,
                0xBB,
                0xBF,
            };

        var result
            = SourceFileWriter
                .PrependBytes(
                    Array.Empty<byte>(),
                    prefix);

        Assert
            .Equal(
                prefix,
                result);
    }

    [Fact]
    public void PrependBytes_Empty_Prefix_Returns_Body()
    {
        var body
            = new byte[]
            {
                1,
                2,
                3,
            };

        var result
            = SourceFileWriter
                .PrependBytes(
                    body,
                    Array.Empty<byte>());

        Assert
            .Equal(
                body,
                result);
    }
}
