using Capture2AI.Editor.Core.Annotations;
using Capture2AI.Editor.Core.Commands;
using Capture2AI.Editor.Core.Geometry;
using Capture2AI.Services;
using Xunit;

namespace Capture2AI.Shared.Tests;

public class EditorSessionTabsTests
{
    [Fact]
    public void OpenImageInNewTab_reuses_active_empty_tab_and_opens_new_tab_when_active_has_image()
    {
        var session = new EditorSessionService();
        var empty = session.AddEmptyTab();
        Assert.False(empty.HasImage);

        var img1 = new byte[] { 1, 2, 3 };
        var reused = session.OpenImageInNewTab(img1);
        Assert.Equal(empty.Id, reused.Id);
        Assert.Single(session.Tabs);
        Assert.True(reused.HasImage);

        var img2 = new byte[] { 4, 5, 6 };
        var second = session.OpenImageInNewTab(img2);
        Assert.NotEqual(reused.Id, second.Id);
        Assert.Equal(2, session.Tabs.Count);
        Assert.Equal(second.Id, session.ActiveTabId);
    }

    [Fact]
    public void Tabs_maintain_independent_documents_history_and_zoom()
    {
        var session = new EditorSessionService();
        var tab1 = session.OpenImageInNewTab([1, 2]);
        var tab2 = session.OpenImageInNewTab([3, 4]);

        var rect = new RectangleAnnotation { Box = new BoundingBox(10, 10, 50, 40) };
        tab1.History.Push(new AddAnnotationCommand(rect), tab1.Document);
        tab1.Zoom = 1.5;

        Assert.Single(tab1.Document.Annotations);
        Assert.True(tab1.History.CanUndo);
        Assert.Empty(tab2.Document.Annotations);
        Assert.False(tab2.History.CanUndo);
        Assert.Equal(1.0, tab2.Zoom);

        Assert.True(session.SelectTab(tab1.Id));
        Assert.Same(tab1, session.ActiveTab);
        Assert.Equal(1.5, session.ActiveTab!.Zoom);
    }

    [Fact]
    public void ConsumePendingIntoTab_adds_new_tab_without_discarding_existing_tabs()
    {
        var session = new EditorSessionService();
        var first = session.OpenImageInNewTab([10, 20]);

        session.Load([30, 40]);
        var second = session.ConsumePendingIntoTab();

        Assert.NotNull(second);
        Assert.NotEqual(first.Id, second!.Id);
        Assert.Equal(2, session.Tabs.Count);
        Assert.False(session.HasPending);
        Assert.Same(second, session.ActiveTab);
    }

    [Fact]
    public void CloseTab_selects_adjacent_tab_and_clears_active_when_last_closed()
    {
        var session = new EditorSessionService();
        var t1 = session.OpenImageInNewTab([1]);
        var t2 = session.OpenImageInNewTab([2]);
        var t3 = session.OpenImageInNewTab([3]);

        // アクティブな t3 を閉じると直前の t2 がアクティブになる
        Assert.True(session.CloseTab(t3.Id));
        Assert.Equal(t2.Id, session.ActiveTabId);

        // 非アクティブな t1 を閉じても t2 のまま
        Assert.True(session.CloseTab(t1.Id));
        Assert.Equal(t2.Id, session.ActiveTabId);

        // 最後の t2 を閉じると ActiveTab は null
        Assert.True(session.CloseTab(t2.Id));
        Assert.Empty(session.Tabs);
        Assert.Null(session.ActiveTab);
    }

    [Fact]
    public void Adding_tabs_beyond_MaxTabs_throws_InvalidOperationException()
    {
        var session = new EditorSessionService();
        for (var i = 0; i < EditorSessionService.MaxTabs; i++)
            session.OpenImageInNewTab([(byte)i]);

        Assert.Throws<InvalidOperationException>(() => session.AddEmptyTab());
        Assert.Throws<InvalidOperationException>(() => session.OpenImageInNewTab([99]));
    }

    [Fact]
    public void Tab_titles_bind_to_opened_images_and_preserve_custom_names()
    {
        var session = new EditorSessionService();
        var empty = session.AddEmptyTab();
        Assert.Equal(string.Empty, empty.Title);

        // 空タブへ画像を読み込むと、その画像の固定タイトルが付く
        session.Load([1, 2, 3], "キャプチャ 14:25:00");
        var loaded = session.ConsumePendingIntoTab();
        Assert.NotNull(loaded);
        Assert.Equal(empty.Id, loaded!.Id);
        Assert.Equal("キャプチャ 14:25:00", loaded.Title);
        Assert.False(loaded.IsCustomTitle);

        // 保存ファイル名など自動タイトルは未カスタマイズ時のみ反映される
        Assert.True(session.RenameTab(loaded.Id, "diagram.png", isCustom: false));
        Assert.Equal("diagram.png", loaded.Title);
        Assert.False(loaded.IsCustomTitle);

        // ユーザーが明示的にリネームしたタブ名は固定され、自動リネームで上書きされない
        Assert.True(session.RenameTab(loaded.Id, "要件図メモ", isCustom: true));
        Assert.Equal("要件図メモ", loaded.Title);
        Assert.True(loaded.IsCustomTitle);
        Assert.False(session.RenameTab(loaded.Id, "other.png", isCustom: false));
        Assert.Equal("要件図メモ", loaded.Title);
    }

    [Fact]
    public void Tabs_maintain_independent_scroll_ratios()
    {
        var session = new EditorSessionService();
        var tab1 = session.OpenImageInNewTab([1], "img-1");
        var tab2 = session.OpenImageInNewTab([2], "img-2");

        tab1.Zoom = 2.0;
        tab1.ScrollXRatio = 0.25;
        tab1.ScrollYRatio = 0.75;

        Assert.Equal(1.0, tab2.Zoom);
        Assert.Null(tab2.ScrollXRatio);
        Assert.Null(tab2.ScrollYRatio);

        Assert.True(session.SelectTab(tab1.Id));
        Assert.Equal(2.0, session.ActiveTab!.Zoom);
        Assert.Equal(0.25, session.ActiveTab.ScrollXRatio);
        Assert.Equal(0.75, session.ActiveTab.ScrollYRatio);
    }
}
