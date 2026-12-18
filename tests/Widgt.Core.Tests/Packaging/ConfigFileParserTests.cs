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
        XDocument.Load(Path.Combine(TestContext.CurrentContext.TestDirectory, "ConfigFiles", shortName + ".xml"));
}

[TestFixture]
public class ConfigFileParserTests
{
    private readonly ConfigFileParser parser = new();

    [Test]
    public void Throws_ArgumentNullException_for_a_null_document() =>
        Assert.That(() => parser.Parse((XDocument)null!), Throws.ArgumentNullException);

    [Test]
    public void Throws_ArgumentNullException_for_a_null_stream() =>
        Assert.That(() => parser.Parse((Stream)null!), Throws.ArgumentNullException);

    [Test]
    public void Throws_ConfigFileParseException_for_an_empty_document() =>
        Assert.That(() => parser.Parse(new XDocument()), Throws.InstanceOf<ConfigFileParseException>());

    [Test]
    public void Throws_ConfigFileParseException_for_a_different_root_element()
    {
        // The original test expected ArgumentNullException here, which the old parser never threw.
        var document = XDocument.Parse("<wrong_root xmlns=\"http://www.w3.org/ns/widgets\" id=\"widget_id\"></wrong_root>");
        Assert.That(() => parser.Parse(document), Throws.InstanceOf<ConfigFileParseException>());
    }

    [Test]
    public void If_root_element_is_not_a_widget_element_then_package_is_invalid() =>
        Assert.That(() => parser.Parse(ConfigFiles.Load("InvalidXmlRoot")), Throws.InstanceOf<ConfigFileParseException>());

    [Test]
    public void If_root_element_is_not_in_the_widget_namespace_then_package_is_invalid() =>
        Assert.That(() => parser.Parse(ConfigFiles.Load("WidgetElementNotInWidgetNamespace")), Throws.InstanceOf<ConfigFileParseException>());

    [Test]
    public void Rejects_documents_with_a_DTD()
    {
        // Entity expansion ("billion laughs") and external entities both need a DTD.
        const string Xml = """
            <?xml version="1.0"?>
            <!DOCTYPE widget [<!ENTITY lol "lol"><!ENTITY lol2 "&lol;&lol;&lol;">]>
            <widget xmlns="http://www.w3.org/ns/widgets" id="http://example.com/w"><name>&lol2;</name></widget>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Xml));
        Assert.That(() => parser.Parse(stream), Throws.InstanceOf<ConfigFileParseException>());
    }

    [Test]
    public void Rejects_malformed_xml()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<widget"));
        Assert.That(() => parser.Parse(stream), Throws.InstanceOf<ConfigFileParseException>());
    }

    [Test]
    public void Ignores_non_positive_dimensions()
    {
        var widget = parser.Parse(XDocument.Parse("""<widget xmlns="http://www.w3.org/ns/widgets" id="http://e/w" width="-5" height="0"/>"""));
        Assert.Multiple(() =>
        {
            Assert.That(widget.Width, Is.Null);
            Assert.That(widget.Height, Is.Null);
        });
    }
}

[TestFixture]
public class ConformanceNonLocalized
{
    private Widget widget = null!;

    [SetUp]
    public void SetUp() => widget = ConfigFiles.Parse("W3NonLocalizedExample");

    [Test]
    public void Can_parse_id() => Assert.That(widget.WidgetId, Is.EqualTo("http://example.org/exampleWidget"));

    [Test]
    public void Can_parse_version() => Assert.That(widget.Version, Is.EqualTo("2.0 Beta"));

    [Test]
    public void Can_parse_access_requests()
    {
        Assert.That(widget.AccessRequests, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(widget.AccessRequests[0].Subdomains, Is.False);
            Assert.That(widget.AccessRequests[1].Subdomains, Is.True);
            Assert.That(widget.AccessRequests[0].Origin, Is.EqualTo("http://foo.example.com"));
            Assert.That(widget.AccessRequests[1].Origin, Is.EqualTo("http://example.com:4242"));
        });
    }

    [Test]
    public void Can_parse_height() => Assert.That(widget.Height, Is.EqualTo(200));

    [Test]
    public void Can_parse_width() => Assert.That(widget.Width, Is.EqualTo(400));

    [Test]
    public void Can_parse_name()
    {
        Assert.That(widget.Names, Has.Count.EqualTo(1));
        Assert.That(widget.Names[0].Short, Is.EqualTo("Example 2.0"));
        Assert.That(widget.Names[0].Value, Is.EqualTo("The example Widget!"));
    }

    [Test]
    public void Can_parse_feature()
    {
        Assert.That(widget.Features, Has.Count.EqualTo(1));
        Assert.That(widget.Features[0].Name, Is.EqualTo("http://example.com/camera"));
    }

    [Test]
    public void Parsed_feature_defaults_to_required() => Assert.That(widget.Features[0].Required, Is.True);

    [Test]
    public void Can_parse_feature_params()
    {
        Assert.That(widget.Features[0].Parameters, Has.Count.EqualTo(1));
        Assert.That(widget.Features[0].Parameters[0].Name, Is.EqualTo("autofocus"));
        Assert.That(widget.Features[0].Parameters[0].Value, Is.EqualTo("true"));
    }

    [Test]
    public void Can_parse_preferences()
    {
        Assert.That(widget.Preferences, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(widget.Preferences[0].Name, Is.EqualTo("apikey"));
            Assert.That(widget.Preferences[0].Value, Is.EqualTo("ea31ad3a23fd2f"));
            Assert.That(widget.Preferences[0].Readonly, Is.True);
        });
    }

    [Test]
    public void Can_parse_viewmode_single() => Assert.That(widget.ViewModes, Is.EqualTo(new[] { "fullscreen" }));

    [Test]
    public void Can_parse_description()
    {
        Assert.That(widget.Descriptions, Has.Count.EqualTo(1));
        Assert.That(widget.Descriptions[0].Text, Is.EqualTo("A sample widget to demonstrate some of the possibilities."));
    }

    [Test]
    public void Can_parse_author()
    {
        Assert.That(widget.Author, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(widget.Author!.HRef, Is.EqualTo("http://foo-bar.example.org/"));
            Assert.That(widget.Author.Email, Is.EqualTo("foo-bar@example.org"));
            Assert.That(widget.Author.Contents, Is.EqualTo("Foo Bar Corp"));
        });
    }

    [Test]
    public void Can_parse_icons()
    {
        Assert.That(widget.Icons.Select(i => i.Src), Is.EqualTo(new[] { "icons/example.png", "icons/boo.png" }));
    }

    [Test]
    public void Can_parse_content() => Assert.That(widget.Contents[0].Src, Is.EqualTo("myWidget.html"));

    [Test]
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

        Assert.That(widget.Licenses[0].Contents.Replace("\r", string.Empty), Is.EqualTo(Expected.Replace("\r", string.Empty)));
        Assert.That(widget.Licenses[0].HRef, Is.EqualTo("http://opensource.org/licenses/MIT"));
    }
}
