using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace YeGuo.UI.Prototype;

public partial class MainWindow
{
    // Keep a bounded number of complete visual trees attached so returning to a
    // page avoids rebuilding controls, bindings, menus and decoded images.
    private sealed class CatalogPage
    {
        public string? Key;
        public readonly CancellationTokenSource Lifetime = new();
        public readonly WrapPanel Panel = new() { ItemWidth = TileWidth, ItemHeight = TileHeight };
        public readonly List<Bitmap> Thumbnails = new();
        public readonly List<Image> Images = new();
        public readonly Dictionary<Border, Garment> Cards = new();
    }

    private CatalogPage _activePage = new();
    private readonly List<CatalogPage> _recentPages = new();
    private WrapPanel ItemsPanel => _activePage.Panel;
    private List<Bitmap> _visibleCatalogThumbnails => _activePage.Thumbnails;
    private List<Image> _visibleCatalogImageControls => _activePage.Images;
    private Dictionary<Border, Garment> _visibleCatalogCards => _activePage.Cards;

    private CatalogPage? _nextPage;

    // Populate only the adjacent catalog page, in short idle turns. The active
    // page gets first access to thumbnail workers and obsolete work is cancelled.
    private void PrepareNextCatalogPage(List<Garment> filtered)
    {
        int start = (_page + 1) * _pageSize;
        int end = System.Math.Min(filtered.Count, start + _pageSize);
        string key = $"catalog:{_pageSize}:{_page + 1}:{_filteredCatalogCacheKey}";
        if (_nextPage?.Key == key || _recentPages.Any(p => p.Key == key)) return;
        if (_nextPage != null) RetirePage(_nextPage);
        var page = _nextPage = new CatalogPage { Key = key };
        page.Panel.IsVisible = false;
        CatalogPages.Children.Add(page.Panel);
        void Step()
        {
            if (_nextPage != page || _catalogClosed) return;
            AddGarmentCard(page, filtered[start++]);
            // Resolve button templates off the click path while this page is hidden.
            page.Panel.Children[^1].Measure(new Avalonia.Size(TileWidth, TileHeight));
            if (start < end) Dispatcher.UIThread.Post(Step, DispatcherPriority.ApplicationIdle);
        }
        Dispatcher.UIThread.Post(Step, DispatcherPriority.ApplicationIdle);
    }

    private bool SwitchCatalogPage(string? key)
    {
        var old = _activePage;
        var hit = key == null ? null : _recentPages.FirstOrDefault(p => p.Key == key);
        if (hit != null) _recentPages.Remove(hit);
        if (_nextPage is { } next && next.Key == key)
        {
            _nextPage = null;
            hit = next;
            var filtered = Filtered();
            int start = _page * _pageSize;
            int end = System.Math.Min(filtered.Count, start + _pageSize);
            for (int i = start + next.Panel.Children.Count; i < end; i++)
                AddGarmentCard(next, filtered[i]);
        }
        if (old.Key != null && old.Images.All(image => image.Source != null))
        {
            if (old.Key == key) hit = old;
            else
            {
                old.Panel.IsVisible = false;
                _recentPages.Add(old);
                if (_recentPages.Count > 3)
                {
                    RetirePage(_recentPages[0]);
                    _recentPages.RemoveAt(0);
                }
            }
        }
        else RetirePage(old);

        _activePage = hit ?? new CatalogPage { Key = key };
        ItemsPanel.ItemWidth = (_wardrobeMode || _relatedMode) ? WardrobeTileWidth : TileWidth;
        ItemsPanel.ItemHeight = (_wardrobeMode || _relatedMode) ? WardrobeTileHeight : TileHeight;
        if (hit == null)
        {
            CatalogPages.Children.Add(ItemsPanel);
            return false;
        }
        ItemsPanel.IsVisible = true;
        foreach (var pair in hit.Cards) RefreshCatalogCard(pair.Key, pair.Value);
        return true;
    }

    private void InvalidatePages()
    {
        _activePage.Key = null;
        if (_nextPage != null) RetirePage(_nextPage);
        _nextPage = null;
        foreach (var page in _recentPages) RetirePage(page);
        _recentPages.Clear();
    }

    private void RetirePage(CatalogPage page)
    {
        page.Lifetime.Cancel();
        page.Lifetime.Dispose();
        foreach (var image in page.Images) image.Source = null;
        CatalogPages.Children.Remove(page.Panel);
        Dispatcher.UIThread.Post(() =>
        {
            page.Panel.Children.Clear();
            foreach (var bitmap in page.Thumbnails) bitmap.Dispose();
        }, DispatcherPriority.ApplicationIdle);
    }
}
