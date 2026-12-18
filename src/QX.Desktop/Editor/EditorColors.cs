using System.Xml.Linq;
using Avalonia.Media;
using AvaloniaEdit.Highlighting.Xshd;
using AvaloniaEdit.Highlighting;
using RoslynPad.Editor;

namespace Qx.Desktop.Editor;

public sealed class QxEditorColors : ClassificationHighlightColors
{
    public QxEditorColors(Func<string, Color?> token)
    {
        ArgumentNullException.ThrowIfNull(token);
        DefaultBrush = Ink(token, "QxEditorForegroundBrush", DefaultBrush);
        TypeBrush = Ink(token, "QxSyntaxTypeBrush", TypeBrush);
        MethodBrush = Ink(token, "QxSyntaxMethodBrush", MethodBrush);
        CommentBrush = Ink(token, "QxSyntaxCommentBrush", CommentBrush);
        XmlCommentBrush = Ink(token, "QxSyntaxCommentBrush", XmlCommentBrush);
        KeywordBrush = Ink(token, "QxSyntaxKeywordBrush", KeywordBrush);
        PreprocessorKeywordBrush = Ink(token, "QxSyntaxPreprocessorBrush", PreprocessorKeywordBrush);
        StringBrush = Ink(token, "QxSyntaxStringBrush", StringBrush);
        ParameterBrush = Ink(token, "QxSyntaxParameterBrush", ParameterBrush);
        StaticSymbolBrush = new HighlightingColor { FontWeight = FontWeight.SemiBold };
        BraceMatchingBrush = token("QxEditorBraceMatchBrush") is { } match
            ? new HighlightingColor { Background = new SimpleHighlightingBrush(match) }
            : BraceMatchingBrush;
    }

    public static IHighlightingDefinition CreateCSharpHighlighting(Func<string, Color?> token)
    {
        ArgumentNullException.ThrowIfNull(token);
        using Stream stream = typeof(HighlightingManager).Assembly.GetManifestResourceStream("AvaloniaEdit.Highlighting.Resources.CSharp-Mode.xshd")!;
        XDocument definition = XDocument.Load(stream);
        foreach (XElement element in definition.Descendants().Where(element => element.Name.LocalName == "Color"))
        {
            string key = (string?)element.Attribute("name") switch
            {
                "Comment" => "QxSyntaxCommentBrush",
                "String" or "Char" => "QxSyntaxStringBrush",
                "Preprocessor" => "QxSyntaxPreprocessorBrush",
                "NumberLiteral" => "QxSyntaxNumberBrush",
                "MethodCall" => "QxSyntaxMethodBrush",
                "StringInterpolation" or "Punctuation" => "QxSyntaxPunctuationBrush",
                _ => "QxSyntaxKeywordBrush"
            };
            if (token(key) is { } color)
                element.SetAttributeValue("foreground", color.ToString());
            element.Attribute("fontWeight")?.Remove();
        }
        using var reader = definition.CreateReader();
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    static HighlightingColor Ink(Func<string, Color?> token, string key, HighlightingColor fallback) =>
        token(key) is { } color ? new HighlightingColor { Foreground = new SimpleHighlightingBrush(color) } : fallback;
}
