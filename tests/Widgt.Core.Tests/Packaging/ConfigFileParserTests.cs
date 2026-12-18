// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using System.Text;
using System.Xml.Linq;
using Widgt.Core.Model;
using Widgt.Core.Packaging;

namespace Widgt.Core.Tests.Packaging;

internal static class ConfigFiles
{
    public static Widget Parse(string shortName) => new ConfigFileParser().Parse(Load(shortName));

    public static XDocument Load(string shortName) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ConfigFiles", shortName + ".xml"));
}

public class ConfigFileParserTests
{
    private readonly ConfigFileParser parser = new();

    [Fact]
    public void Throws_ArgumentNullException_for_a_null_document() =>
        Assert.Throws<ArgumentNullException>(() => parser.Parse((XDocument)null!));

    [Fact]
    public void Throws_ArgumentNullException_for_a_null_stream() =>
        Assert.Throws<ArgumentNullException>(() => parser.Parse((Stream)null!));

    [Fact]
    public void Throws_ConfigFileParseException_for_an_empty_document() =>
        Assert.ThrowsAny<ConfigFileParseException>(() => parser.Parse(new XDocument()));

    [Fact]
    public void Throws_ConfigFileParseException_for_a_different_root_element()
    {
        // The original test expected ArgumentNullException here, which the old parser never threw.
        var document = XDocument.Parse(
            "<wrong_root xmlns=\"http://www.w3.org/ns/widgets\" id=\"widget_id\"></wrong_root>"
        );
        Assert.ThrowsAny<ConfigFileParseException>(() => parser.Parse(document));
    }

    [Fact]
    public void If_root_element_is_not_a_widget_element_then_package_is_invalid() =>
        Assert.ThrowsAny<ConfigFileParseException>(() => parser.Parse(ConfigFiles.Load("InvalidXmlRoot")));

    [Fact]
    public void If_root_element_is_not_in_the_widget_namespace_then_package_is_invalid() =>
        Assert.ThrowsAny<ConfigFileParseException>(() =>
            parser.Parse(ConfigFiles.Load("WidgetElementNotInWidgetNamespace"))
        );

    [Fact]
    public void Rejects_documents_with_a_DTD()
    {
        // Entity expansion ("billion laughs") and external entities both need a DTD.
        const string Xml = """
            <?xml version="1.0"?>
            <!DOCTYPE widget [<!ENTITY lol "lol"><!ENTITY lol2 "&lol;&lol;&lol;">]>
            <widget xmlns="http://www.w3.org/ns/widgets" id="http://example.com/w"><name>&lol2;</name></widget>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Xml));
        Assert.ThrowsAny<ConfigFileParseException>(() => parser.Parse(stream));
    }

    [Fact]
    public void Rejects_malformed_xml()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<widget"));
        Assert.ThrowsAny<ConfigFileParseException>(() => parser.Parse(stream));
    }

    [Fact]
    public void Ignores_non_positive_dimensions()
    {
        var widget = parser.Parse(
            XDocument.Parse("""<widget xmlns="http://www.w3.org/ns/widgets" id="http://e/w" width="-5" height="0"/>""")
        );
        Assert.Null(widget.Width);
        Assert.Null(widget.Height);
    }
}

public class ConformanceNonLocalized
{
    private Widget widget = null!;

    public ConformanceNonLocalized() => widget = ConfigFiles.Parse("W3NonLocalizedExample");

    [Fact]
    public void Can_parse_id() => Assert.Equal("http://example.org/exampleWidget", widget.WidgetId);

    [Fact]
    public void Can_parse_version() => Assert.Equal("2.0 Beta", widget.Version);

    [Fact]
    public void Can_parse_access_requests()
    {
        Assert.Equal(2, widget.AccessRequests.Count);
        Assert.False(widget.AccessRequests[0].Subdomains);
        Assert.True(widget.AccessRequests[1].Subdomains);
        Assert.Equal("http://foo.example.com", widget.AccessRequests[0].Origin);
        Assert.Equal("http://example.com:4242", widget.AccessRequests[1].Origin);
    }

    [Fact]
    public void Can_parse_height() => Assert.Equal(200, widget.Height);

    [Fact]
    public void Can_parse_width() => Assert.Equal(400, widget.Width);

    [Fact]
    public void Can_parse_name()
    {
        Assert.Single(widget.Names);
        Assert.Equal("Example 2.0", widget.Names[0].Short);
        Assert.Equal("The example Widget!", widget.Names[0].Value);
    }

    [Fact]
    public void Can_parse_feature()
    {
        Assert.Single(widget.Features);
        Assert.Equal("http://example.com/camera", widget.Features[0].Name);
    }

    [Fact]
    public void Parsed_feature_defaults_to_required() => Assert.True(widget.Features[0].Required);

    [Fact]
    public void Can_parse_feature_params()
    {
        Assert.Single(widget.Features[0].Parameters);
        Assert.Equal("autofocus", widget.Features[0].Parameters[0].Name);
        Assert.Equal("true", widget.Features[0].Parameters[0].Value);
    }

    [Fact]
    public void Can_parse_preferences()
    {
        Assert.Single(widget.Preferences);
        Assert.Equal("apikey", widget.Preferences[0].Name);
        Assert.Equal("ea31ad3a23fd2f", widget.Preferences[0].Value);
        Assert.True(widget.Preferences[0].Readonly);
    }

    [Fact]
    public void Can_parse_viewmode_single() => Assert.Equal(new[] { "fullscreen" }, widget.ViewModes);

    [Fact]
    public void Can_parse_description()
    {
        Assert.Single(widget.Descriptions);
        Assert.Equal("A sample widget to demonstrate some of the possibilities.", widget.Descriptions[0].Text);
    }

    [Fact]
    public void Can_parse_author()
    {
        Assert.NotNull(widget.Author);
        Assert.Equal("http://foo-bar.example.org/", widget.Author!.HRef);
        Assert.Equal("foo-bar@example.org", widget.Author.Email);
        Assert.Equal("Foo Bar Corp", widget.Author.Contents);
    }

    [Fact]
    public void Can_parse_icons()
    {
        Assert.Equal(new[] { "icons/example.png", "icons/boo.png" }, widget.Icons.Select(i => i.Src));
    }

    [Fact]
    public void Can_parse_content() => Assert.Equal("myWidget.html", widget.Contents[0].Src);

    [Fact]
    public void Can_parse_license()
    {
        const string Expected = """
            Example license (based on MIT License)
                    Copyright (c) 2008 The Foo Bar Corp.
                    THE SOFTWARE IS PROVIDED 'AS IS', WITHOUT WARRANTY OF ANY KIND, EXPRESS
                    OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
                    MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
                    IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
                    CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
                    INSULT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
                    SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
            """;

        Assert.Equal(Expected.Replace("\r", string.Empty), widget.Licenses[0].Contents.Replace("\r", string.Empty));
        Assert.Equal("http://opensource.org/licenses/MIT", widget.Licenses[0].HRef);
    }
}
