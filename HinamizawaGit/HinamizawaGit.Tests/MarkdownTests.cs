using HinamizawaGit.Core;

namespace HinamizawaGit.Tests;

public class MarkdownTests
{
    private static string Plain(IReadOnlyList<MdInline> inlines) => string.Concat(inlines.Select(i => i.Plain));

    private static string Kinds(IReadOnlyList<MdInline> inlines) => string.Join(",", inlines.Select(i => i.Kind));

    [Fact]
    public void Blocks_headings_paragraphs_rules_quotes_code()
    {
        var blocks = Markdown.Parse("# 제목\n\n첫 줄\n둘째 줄\n\n---\n> 인용\n이어짐\n\n```cs\nvar a = 1;\n\n  b();\n```\n큰 제목\n===");
        Assert.Collection(blocks,
            b => Assert.Equal((1, "제목"), (((MdHeading)b).Level, Plain(((MdHeading)b).Inlines))),
            b =>
            {
                var p = (MdParagraph)b;
                Assert.Equal("첫 줄\n둘째 줄", Plain(p.Inlines));     // 줄바꿈은 그대로 (GitHub 댓글처럼)
                Assert.Equal("Text,Break,Text", Kinds(p.Inlines));
            },
            b => Assert.IsType<MdRule>(b),
            b =>
            {
                var q = (MdQuote)b;
                Assert.Equal("인용\n이어짐", Plain(((MdParagraph)Assert.Single(q.Blocks)).Inlines));
            },
            b => Assert.Equal(("cs", "var a = 1;\n\n  b();"), (((MdCode)b).Language, ((MdCode)b).Text)),
            b => Assert.Equal((1, "큰 제목"), (((MdHeading)b).Level, Plain(((MdHeading)b).Inlines))));
    }

    [Fact]
    public void Unclosed_fence_takes_the_rest()
    {
        var code = Assert.IsType<MdCode>(Assert.Single(Markdown.Parse("```\na\nb")));
        Assert.Equal("a\nb", code.Text);
    }

    [Fact]
    public void Lists_nested_ordered_and_tasks()
    {
        var blocks = Markdown.Parse("- 하나\n- 둘\n  - 안쪽\n  - [x] 끝낸 일\n- [ ] 할 일\n\n3. 셋\n4. 넷");
        Assert.Equal(2, blocks.Count);
        var list = (MdList)blocks[0];
        Assert.False(list.Ordered);
        Assert.Equal(3, list.Items.Count);
        Assert.Null(list.Items[0].Checked);
        var nested = Assert.IsType<MdList>(list.Items[1].Blocks[1]);
        Assert.Equal(2, nested.Items.Count);
        Assert.True(nested.Items[1].Checked);
        Assert.Equal("끝낸 일", Plain(((MdParagraph)nested.Items[1].Blocks[0]).Inlines));
        Assert.False(list.Items[2].Checked);

        var ordered = (MdList)blocks[1];
        Assert.True(ordered.Ordered);
        Assert.Equal(3, ordered.Start);
        Assert.Equal(2, ordered.Items.Count);
    }

    [Fact]
    public void List_items_separated_by_blank_lines_stay_one_list()
    {
        var list = Assert.IsType<MdList>(Assert.Single(Markdown.Parse("1. 하나\n\n2. 둘\n\n   둘의 두 번째 문단")));
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(2, list.Items[1].Blocks.Count);
    }

    [Fact]
    public void Paragraph_then_list_and_lazy_lines()
    {
        var blocks = Markdown.Parse("바꾼 것:\n- 가\n이어진 줄\n- 나");
        Assert.IsType<MdParagraph>(blocks[0]);
        var list = Assert.IsType<MdList>(blocks[1]);
        Assert.Equal("가\n이어진 줄", Plain(((MdParagraph)list.Items[0].Blocks[0]).Inlines));
        // 문단 중간의 "2." 같은 숫자는 목록이 아님
        Assert.IsType<MdParagraph>(Assert.Single(Markdown.Parse("버전은\n2. 이 맞음")));
    }

    [Fact]
    public void Tables_with_alignment_and_escaped_pipes()
    {
        var t = Assert.IsType<MdTable>(Assert.Single(Markdown.Parse("| 이름 | 값 | 비고 |\n|:--|--:|:-:|\n| a | `x|y` | c \\| d |\n| 짧음 |")));
        Assert.Equal(new[] { MdAlign.Left, MdAlign.Right, MdAlign.Center }, t.Align);
        Assert.Equal("이름,값,비고", string.Join(",", t.Header.Select(Plain)));
        Assert.Equal(2, t.Rows.Count);
        Assert.Equal("x|y", Plain(t.Rows[0][1]));
        Assert.Equal(MdInlineKind.Code, t.Rows[0][1][0].Kind);
        Assert.Equal("c | d", Plain(t.Rows[0][2]));
        Assert.Equal("", Plain(t.Rows[1][2]));   // 모자란 칸은 빈칸
    }

    [Fact]
    public void Inline_emphasis_code_links_mentions()
    {
        var p = Markdown.ParseInlines("**굵게** *기울임* ~~취소~~ `a*b*` [링크](https://x.io/a \"t\") @hanyu #12 snake_case_name");
        Assert.Equal("Bold,Text,Italic,Text,Strike,Text,Code,Text,Link,Text,Mention,Text,Mention,Text", Kinds(p));
        Assert.Equal("a*b*", p[6].Text);
        Assert.Equal("https://x.io/a", p[8].Url);
        Assert.Equal("링크", p[8].Plain);
        Assert.Equal("@hanyu", p[10].Text);
        Assert.Equal("#12", p[12].Text);
        Assert.Equal(" snake_case_name", p[13].Text);
    }

    [Fact]
    public void Inline_edge_cases()
    {
        // 짝 없는 표시, 이스케이프, 공백 뒤 표시는 그대로 글자
        Assert.Equal("Text", Kinds(Markdown.ParseInlines("2 * 3 * 4")));
        Assert.Equal("*그대로*", Plain(Markdown.ParseInlines(@"\*그대로\*")));
        // 겹친 서식
        var nested = Assert.Single(Markdown.ParseInlines("**굵게 *안쪽* 끝**"));
        Assert.Equal(MdInlineKind.Bold, nested.Kind);
        Assert.Equal("Text,Italic,Text", Kinds(nested.Children!));
        var triple = Assert.Single(Markdown.ParseInlines("***둘 다***"));
        Assert.Equal((MdInlineKind.Bold, MdInlineKind.Italic), (triple.Kind, triple.Children![0].Kind));
        var tail = Assert.Single(Markdown.ParseInlines("**a *b***"));
        Assert.Equal("Text,Italic", Kinds(tail.Children!));
        // 맨 주소는 끝 문장부호를 빼고 링크
        var url = Markdown.ParseInlines("보기: https://github.com/a/b/pull/3. 끝");
        Assert.Equal("https://github.com/a/b/pull/3", url[1].Url);
        Assert.Equal(". 끝", url[2].Text);
        Assert.Equal("https://a.io/x_(y)", Markdown.ParseInlines("(https://a.io/x_(y))")[1].Url);
        // 이메일 안의 @ 는 사람 이름 아님
        Assert.Equal("Text", Kinds(Markdown.ParseInlines("me@example.com")));
        // 그림
        var img = Assert.Single(Markdown.ParseInlines("![화면](https://x.io/a.png)"));
        Assert.Equal((MdInlineKind.Image, "화면", "https://x.io/a.png"), (img.Kind, img.Text, img.Url));
    }

    // ===================== 쓰기 칸 도우미 =====================

    private static string Show(TextEdit e)
        => e.Text.Insert(e.SelectionStart + e.SelectionLength, "]").Insert(e.SelectionStart, "[");

    [Fact]
    public void Wrap_selection_word_or_empty_and_toggle_off()
    {
        Assert.Equal("a **[bc]** d", Show(MarkdownEdit.Wrap("a bc d", 2, 2, "**")));
        Assert.Equal("a **[bc]** d", Show(MarkdownEdit.Wrap("a bc d", 3, 0, "**")));          // 커서만 = 낱말
        Assert.Equal("a **[]** d", Show(MarkdownEdit.Wrap("a  d", 2, 0, "**")));            // 낱말 없으면 빈 표시
        Assert.Equal("a [bc] d", Show(MarkdownEdit.Wrap("a **bc** d", 4, 2, "**")));         // 다시 누르면 풂
        Assert.Equal("a [bc] d", Show(MarkdownEdit.Wrap("a **bc** d", 2, 6, "**")));
        Assert.Equal("a *[bc]* ", Show(MarkdownEdit.Wrap("a bc ", 2, 3, "*")));              // 끝 공백은 밖으로
        Assert.Equal("**_[b]_**", Show(MarkdownEdit.Wrap("**b**", 2, 1, "_")));
    }

    [Fact]
    public void Code_inline_or_block()
    {
        Assert.Equal("`[x]`", Show(MarkdownEdit.Code("x", 0, 1)));
        Assert.Equal("앞\n```\n[a\nb]\n```\n뒤", Show(MarkdownEdit.Code("앞\na\nb\n뒤", 2, 4)));
        Assert.Equal("앞 \n```\n[a\nb]\n```", Show(MarkdownEdit.Code("앞 a\nb", 2, 3)));
    }

    [Fact]
    public void Link_selects_url_placeholder()
    {
        Assert.Equal("보기 [문서]([url])", Show(MarkdownEdit.Link("보기 문서", 3, 2)));
        Assert.Equal("[[]](https://a.io)", Show(MarkdownEdit.Link("https://a.io", 0, 12)));
        Assert.Equal("a [[]](url)", Show(MarkdownEdit.Link("a ", 2, 0)));
        Assert.Equal("[문서](https://a.io)[] 끝", Show(MarkdownEdit.PasteLink("문서 끝", 0, 2, "https://a.io")!.Value));
        Assert.Null(MarkdownEdit.PasteLink("문서", 0, 0, "https://a.io"));
        Assert.Null(MarkdownEdit.PasteLink("문서", 0, 2, "그냥 글"));
    }

    [Fact]
    public void Prefix_toggles_on_each_line()
    {
        Assert.Equal("- a\n- b", MarkdownEdit.Prefix("a\nb", 0, 3, LinePrefix.Bullet).Text);
        Assert.Equal("a\nb", MarkdownEdit.Prefix("- a\n- b", 0, 7, LinePrefix.Bullet).Text);
        Assert.Equal("1. a\n\n2. b", MarkdownEdit.Prefix("- a\n\nb", 0, 6, LinePrefix.Numbered).Text);
        Assert.Equal("- [ ] a", MarkdownEdit.Prefix("- a", 1, 0, LinePrefix.Task).Text);
        Assert.Equal("> 인용", MarkdownEdit.Prefix("인용", 1, 0, LinePrefix.Quote).Text);
        Assert.Equal("### 제목", MarkdownEdit.Prefix("## 제목", 0, 0, LinePrefix.Heading).Text);
        Assert.Equal("제목", MarkdownEdit.Prefix("### 제목", 0, 0, LinePrefix.Heading).Text);
        // 한 줄이면 줄 끝에 커서. 줄 끝 \n 까지 고르면 다음 줄은 안 건드림
        var e = MarkdownEdit.Prefix("x\ny", 0, 0, LinePrefix.Bullet);
        Assert.Equal(("- x\ny", 3), (e.Text, e.SelectionStart));
        Assert.Equal("- x\ny", MarkdownEdit.Prefix("x\ny", 0, 2, LinePrefix.Bullet).Text);
    }

    [Fact]
    public void Enter_continues_lists_and_quotes()
    {
        Assert.Equal("- a\n- []", Show(MarkdownEdit.Enter("- a", 3)!.Value));
        Assert.Equal("  9. a\n  10. []", Show(MarkdownEdit.Enter("  9. a", 6)!.Value));
        Assert.Equal("- [x] a\n- [ ] []", Show(MarkdownEdit.Enter("- [x] a", 7)!.Value));
        Assert.Equal("> a\n> []", Show(MarkdownEdit.Enter("> a", 3)!.Value));
        Assert.Equal("- a\n- []b", Show(MarkdownEdit.Enter("- ab", 3)!.Value));                 // 줄 중간이면 뒤를 새 항목으로
        Assert.Equal("- a\n[]", Show(MarkdownEdit.Enter("- a\n- ", 6)!.Value));               // 빈 항목이면 목록 끝
        Assert.Equal("- a\n[]\n뒤", Show(MarkdownEdit.Enter("- a\n- [ ] \n뒤", 10)!.Value));
        Assert.Null(MarkdownEdit.Enter("그냥 글", 2));
        Assert.Null(MarkdownEdit.Enter("- a", 0));                                            // 표시 앞이면 보통 Enter
    }

    [Fact]
    public void Tab_indents_list_items_under_previous_sibling()
    {
        Assert.Equal("- a\n  - []b", Show(MarkdownEdit.Indent("- a\n- b", 6, 0, outdent: false)!.Value));
        Assert.Equal("1. a\n   - b", MarkdownEdit.Indent("1. a\n- b", 6, 0, false)!.Value.Text);
        Assert.Equal("- a\n- b", MarkdownEdit.Indent("- a\n  - b", 8, 0, true)!.Value.Text);
        Assert.Equal("- a", MarkdownEdit.Indent("- a", 2, 0, false)!.Value.Text);                 // 첫 항목은 그대로
        Assert.Null(MarkdownEdit.Indent("그냥 글", 0, 0, false));
        // 여러 줄 고르고 Tab
        Assert.Equal("- a\n  - b\n  - c", MarkdownEdit.Indent("- a\n- b\n- c", 4, 7, false)!.Value.Text);
        Assert.Equal("- a\n- b\n- c", MarkdownEdit.Indent("- a\n  - b\n  - c", 4, 11, true)!.Value.Text);
    }
}
