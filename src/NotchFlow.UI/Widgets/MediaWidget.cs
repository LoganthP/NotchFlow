using FontWeight = global::Windows.UI.Text.FontWeight;
using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using NotchFlow.Core.Platform;
using NotchFlow.Core.Theming;
using NotchFlow.Core.Widgets;
using NotchFlow.Modules.Media;
using NotchFlow.UI.Controls;
using Windows.Foundation;

namespace NotchFlow.UI.Widgets;

/// <summary>
/// Liquid-glass media player integrated with the centralized material system.
/// Live metadata comes strictly from Windows SMTC (title, artist, album, timeline, allowed transport controls,
/// and genuine track artwork — browser placeholders are filtered out, nothing is fabricated).
/// Supports expressive decorative sinusoidal waveform progress, artwork-derived atmospheric tint, smooth
/// artwork crossfades, floating source badge, and zero-dead-space inline volume &amp; timeline controls.
/// </summary>
public sealed partial class MediaWidget : WidgetView
{
    private readonly Grid _artContainer = new();
    private readonly Border _art = new() { CornerRadius = new CornerRadius(14) };
    private readonly Image _artImage = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    private readonly UIElement _artSampleGraphic;
    private readonly FontIcon _artFallback = Ui.Icon("\uE8D6", 22, new SolidColorBrush(Microsoft.UI.Colors.White));
    private readonly Border _sourceBadge;
    private readonly FontIcon _sourceBadgeGlyph;
    private readonly TextBlock _title = new();
    private readonly TextBlock _artist = new();
    private readonly TextBlock _album = new();
    private readonly TextBlock _source = new();
    private readonly TextBlock _elapsed = Ui.Text("0:00", 11, new SolidColorBrush(Microsoft.UI.Colors.Gray), tabular: true);
    private readonly TextBlock _total = Ui.Text("", 11, new SolidColorBrush(Microsoft.UI.Colors.Gray), tabular: true);
    private readonly Slider _seek = new() { Minimum = 0, StepFrequency = 1, IsThumbToolTipEnabled = false, Margin = new Thickness(0, -6, 0, -6) };
    private readonly WaveformTimeline _waveTrack;
    private readonly Grid _progress = new() { ColumnSpacing = 3, Height = 5, IsHitTestVisible = false };
    private readonly Button _prev, _play, _next, _muteBtn;
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, StepFrequency = 1, Width = 96, Margin = new Thickness(0, -6, 0, -6) };
    private readonly Button _sessions = new()
    {
        FontSize = 11.5,
        Padding = new Thickness(10, 4, 10, 4),
        CornerRadius = new CornerRadius(12),
        BorderThickness = new Thickness(1),
        MaxWidth = 240,
    };
    private readonly TextBlock _sessionsLabel = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 };
    private readonly PlaybackBars _bars = new();
    private readonly Grid _timelineSection = new() { RowSpacing = 4 };
    private readonly StackPanel _volumeRow;
    private readonly Border _root = new();
    private readonly Grid _content = new();
    private readonly StackPanel _empty;
    private readonly MediaOptions _o;
    private Brush _activeAccent;
    private bool _seeking;
    private bool _volumeDragging;
    private string? _shownArtKey;

    public MediaWidget(WidgetContext ctx, WidgetDescriptor d, WidgetPresentation mode) : base(ctx, d, mode)
    {
        _o = ctx.Settings.Widgets.Media;
        var mono = _o.Layout == MediaLayoutPreset.Monochrome;
        _activeAccent = mono ? P.Text : AccentBrush;

        _artSampleGraphic = BuildSampleCover();
        _artSampleGraphic.Visibility = ctx.Simulated ? Visibility.Visible : Visibility.Collapsed;
        _artFallback.Visibility = ctx.Simulated ? Visibility.Collapsed : Visibility.Visible;

        _art.Child = new Grid { Children = { _artFallback, _artSampleGraphic, _artImage } };
        _art.BorderBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(44, 255, 255, 255));
        _art.BorderThickness = new Thickness(1);
        var backdrop = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        backdrop.GradientStops.Add(new GradientStop { Color = P.Interactive.Color, Offset = 0 });
        backdrop.GradientStops.Add(new GradientStop { Color = P.AccentSoft.Color, Offset = 1 });
        _art.Background = backdrop;
        _artFallback.Foreground = _activeAccent;
        AutomationProperties.SetName(_art, "Album artwork");

        _sourceBadgeGlyph = Ui.Icon("\uE8D6", 10, P.OnAccent);
        _sourceBadge = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(7),
            Background = _activeAccent,
            BorderBrush = P.Background,
            BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -4, -4),
            Child = _sourceBadgeGlyph,
            Visibility = !IsCompact && _o.ShowSourceIcon ? Visibility.Visible : Visibility.Collapsed,
        };
        _artContainer.Children.Add(_art);
        _artContainer.Children.Add(_sourceBadge);

        StyleText(_title, Fs(_o.TitleSize), P.Text, Weight(Ui.Weight(_o.TitleWeight, FontWeights.SemiBold)), maxLines: _o.Marquee ? 1 : 2);
        StyleText(_artist, Fs(13), P.TextSecondary, FontWeights.Medium, 1);
        StyleText(_album, Fs(11.5), P.TextSecondary, FontWeights.Normal, 1);
        StyleText(_source, Fs(11), P.TextSecondary, FontWeights.Normal, 1);
        _elapsed.FontFamily = _total.FontFamily = new FontFamily(Ui.MonoFont);
        _elapsed.Foreground = _total.Foreground = P.TextSecondary;

        _waveTrack = new WaveformTimeline(ctx.Dispatcher, _activeAccent, P.Interactive);

        _seek.Foreground = _activeAccent;
        _volume.Foreground = _activeAccent;
        _bars.SetColor(_activeAccent);

        var size = _o.ControlSize;
        var glassBtnBg = new SolidColorBrush(global::Windows.UI.Color.FromArgb(22, 255, 255, 255));
        _prev = Ui.IconButton("\uE892", "Previous track", P, () => Act("previous"), Math.Max(30, size - 6), 14, glassBtnBg);
        _play = Ui.IconButton("\uE768", "Play", P, () => Act("playpause"), size + 2, 17, _activeAccent);
        ((FontIcon)_play.Content).Foreground = mono ? P.Background : P.OnAccent;
        _next = Ui.IconButton("\uE893", "Next track", P, () => Act("next"), Math.Max(30, size - 6), 14, glassBtnBg);

        AutomationProperties.SetName(_seek, "Playback position");
        _seek.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { _seeking = true; Ctx.Interacting?.Invoke(true); }), true);
        _seek.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => EndSeek()), true);
        _seek.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndSeek()), true);
        _seek.ValueChanged += (_, e) =>
        {
            if (_seeking)
            {
                _elapsed.Text = Time(TimeSpan.FromSeconds(e.NewValue));
                if (_seek.Maximum > 0) _waveTrack.SetProgress(e.NewValue / _seek.Maximum);
            }
        };

        AutomationProperties.SetName(_volume, "System volume");
        _volume.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { _volumeDragging = true; Ctx.Interacting?.Invoke(true); }), true);
        _volume.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => { _volumeDragging = false; Ctx.Interacting?.Invoke(false); }), true);
        _volume.ValueChanged += (_, e) =>
        {
            if (!Ctx.Preview && (_volumeDragging || _volume.FocusState == FocusState.Keyboard))
            {
                Ctx.S.Audio?.SetLevel(e.NewValue / 100);
            }
        };
        _muteBtn = Ui.IconButton("\uE767", "Mute or unmute system volume", P, () =>
        {
            if (!Ctx.Preview && Ctx.S.Audio is { } audio) audio.SetMuted(!audio.State.IsMuted);
        }, 24, 11.5);
        _volumeRow = Ui.Row(4, _muteBtn, _volume);
        _volumeRow.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(_volumeRow, "System volume");

        AutomationProperties.SetName(_sessions, "Switch media source");
        _sessions.Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(22, 255, 255, 255));
        _sessions.BorderBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(36, 255, 255, 255));
        _sessions.Content = Ui.Row(6, Ui.Icon("\uE8AB", 11, P.TextSecondary), _sessionsLabel);
        _sessions.Click += (_, _) => ShowSessionsFlyout();

        BuildTimelineSection();

        _empty = Ui.Column(Ui.S1,
            Ui.Row(Ui.S2, Ui.Icon("\uE8D6", 16, P.TextSecondary), Ui.Text("Nothing playing", Fs(14), P.Text, FontWeights.SemiBold)),
            Ui.Text("Start music or a video in Spotify, a browser or any Windows media player.",
                Fs(12), P.TextSecondary, wrap: true, maxLines: 3));

        _root.CornerRadius = new CornerRadius(16);
        BuildLayout();
    }

    private void BuildTimelineSection()
    {
        _timelineSection.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _timelineSection.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var trackHost = new Grid { Height = 20, VerticalAlignment = VerticalAlignment.Center };
        if (_o.Progress == ProgressStyle.Wave)
        {
            trackHost.Children.Add(_waveTrack);
            _seek.Opacity = 0.01;
            trackHost.Children.Add(_seek);
        }
        else if (_o.Progress is ProgressStyle.Dots or ProgressStyle.Thick)
        {
            var count = _o.Progress == ProgressStyle.Dots ? 26 : 1;
            for (var i = 0; i < count; i++)
            {
                _progress.ColumnDefinitions.Add(new ColumnDefinition());
                var segment = new Border { CornerRadius = new CornerRadius(3), Background = _activeAccent, HorizontalAlignment = HorizontalAlignment.Left };
                Grid.SetColumn(segment, i);
                _progress.Children.Add(segment);
            }
            _seek.Opacity = 0.01;
            trackHost.Children.Add(_progress);
            trackHost.Children.Add(_seek);
            _progress.SizeChanged += (_, _) => UpdatePosition();
        }
        else
        {
            trackHost.Children.Add(_seek);
        }
        _timelineSection.Children.Add(trackHost);

        // Compact footer row beneath track: 0:31  |  [🔊 ───●───]  |  -1:28
        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _volumeRow.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(_volumeRow, 1);
        Grid.SetColumn(_total, 2);
        footer.Children.Add(_elapsed);
        footer.Children.Add(_volumeRow);
        footer.Children.Add(_total);
        Grid.SetRow(footer, 1);
        _timelineSection.Children.Add(footer);
    }

    protected override IEnumerable<IDisposable> Subscribe()
    {
        if (Ctx.Simulated) yield break;
        if (Ctx.S.Media is { } media)
        {
            void OnChanged(object? s, EventArgs e) => OnUi(Refresh);
            media.SessionsChanged += OnChanged;
            yield return new ActionDisposable(() => media.SessionsChanged -= OnChanged);
        }
        if (Ctx.S.Audio is { } audio)
        {
            void OnVolume(object? s, (VolumeState State, bool IsOwnChange) e) => OnUi(RefreshVolume);
            audio.Changed += OnVolume;
            yield return new ActionDisposable(() => audio.Changed -= OnVolume);
        }
        yield return Ctx.S.Events.Subscribe<MediaArtworkChanged>(e => OnUi(() =>
        {
            if (e.TrackKey != Ctx.S.Media?.CurrentSession?.TrackKey) return;
            Ctx.LatestArtwork = e;
            Refresh();
        }));
        if (!IsCompact)
        {
            yield return Every(TimeSpan.FromSeconds(1), UpdatePosition);
        }
    }

    public override void Refresh()
    {
        var media = Ctx.S.Media;
        var s = Session;
        var hasMedia = s is not null && s.Status is not (PlaybackStatus.Stopped or PlaybackStatus.Unknown)
            && (!string.IsNullOrWhiteSpace(s.Title) || s.Status == PlaybackStatus.Playing);
        _content.Visibility = hasMedia ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = hasMedia ? Visibility.Collapsed : Visibility.Visible;
        if (media is null && !Ctx.Simulated)
        {
            _empty.Children.Clear();
            _empty.Children.Add(Unavailable("Windows media controls are not available on this system."));
        }
        if (!hasMedia || s is null)
        {
            _shownArtKey = null;
            _artImage.Source = null;
            _artImage.Opacity = 0;
            _artFallback.Visibility = Ctx.Simulated ? Visibility.Collapsed : Visibility.Visible;
            _bars.SetState(false, false);
            _waveTrack.SetState(false, false);
            return;
        }

        var playing = s.Status == PlaybackStatus.Playing;
        var video = s.IsVideo;
        _title.Text = !string.IsNullOrWhiteSpace(s.Title) ? s.Title : (video ? $"Playing video in {s.SourceAppName}" : $"Playing in {s.SourceAppName}");
        ToolTipService.SetToolTip(_title, _title.Text);
        _artist.Text = s.Artist ?? s.AlbumArtist ?? (video ? $"Video · {s.SourceAppName}" : string.Empty);
        ToolTipService.SetToolTip(_artist, _artist.Text);
        ToolTipService.SetToolTip(_album, s.Album ?? "");
        _artist.Visibility = _artist.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _album.Text = s.Album ?? string.Empty;
        _album.Visibility = string.IsNullOrWhiteSpace(s.Album) || !_o.ShowAlbum || !(IsLargeCard || IsExpanded) ? Visibility.Collapsed : Visibility.Visible;
        _source.Text = _o.ShowSourceIcon ? (video ? $"Video · {s.SourceAppName}" : s.SourceAppName) : string.Empty;
        _source.Visibility = _o.ShowSourceIcon && (_o.Layout == MediaLayoutPreset.ArtworkFocused || video) ? Visibility.Visible : Visibility.Collapsed;
        _sourceBadgeGlyph.Glyph = video ? "\uE714" : "\uE8D6";
        _artFallback.Glyph = video ? "\uE714" : "\uE8D6";
        ToolTipService.SetToolTip(_sourceBadge, video ? $"Video · {s.SourceAppName}" : s.SourceAppName);
        if (!IsCompact && video && Mode != WidgetPresentation.Workspace)
        {
            var baseH = Math.Min(_art.Height, 72);
            _art.Width = _artContainer.Width = Math.Round(baseH * 1.55);
            _art.Height = _artContainer.Height = baseH;
        }
        else if (!IsCompact)
        {
            _art.Width = _artContainer.Width = _art.Height;
            _artContainer.Height = _art.Height;
        }

        _prev.IsEnabled = s.CanGoPrevious;
        _next.IsEnabled = s.CanGoNext;
        _play.IsEnabled = s.CanPlayPause;
        ((FontIcon)_play.Content).Glyph = playing ? "\uE769" : "\uE768";
        AutomationProperties.SetName(_play, playing ? "Pause" : "Play");
        ToolTipService.SetToolTip(_play, playing ? "Pause" : "Play");

        var allowAnim = !Ctx.ReducedMotion && !Ctx.Settings.Appearance.DisableAdvancedEffects
            && Ctx.Settings.Appearance.Material.Quality != VisualQualityMode.Performance;
        _bars.SetState(playing, _o.ShowWaveform && allowAnim);
        _bars.Visibility = _o.ShowWaveform ? Visibility.Visible : Visibility.Collapsed;
        _waveTrack.SetState(playing, allowAnim);

        var showInlineVolume = (IsExpanded || IsLargeCard) && (Ctx.Simulated || Ctx.S.Audio is { IsSupported: true })
            && _o.Layout is not (MediaLayoutPreset.Compact or MediaLayoutPreset.MinimalHorizontal);
        _volumeRow.Visibility = showInlineVolume ? Visibility.Visible : Visibility.Collapsed;

        if (s.Duration is { } d)
        {
            _timelineSection.Visibility = _o.Progress == ProgressStyle.Hidden ? Visibility.Collapsed : Visibility.Visible;
            _seek.Maximum = Math.Max(1, d.TotalSeconds);
            _seek.IsEnabled = s.CanSeek;
            ToolTipService.SetToolTip(_seek, s.CanSeek ? "Drag to seek" : $"{s.SourceAppName} does not allow seeking");
            _total.Text = "−" + Time(d);
        }
        else
        {
            _timelineSection.Visibility = Visibility.Collapsed;
        }
        UpdatePosition();
        if (Ctx.Simulated)
        {
            _sessions.Visibility = Visibility.Collapsed;
            _volume.Value = 58;
            ApplyArtworkAccent(ColorToken.FromHex("#F472B6"));
            return;
        }
        RefreshSessions(media!);
        RefreshVolume();
        _ = RefreshArtworkAsync();
    }

    private void BuildLayout()
    {
        var focused = _o.Layout == MediaLayoutPreset.ArtworkFocused;
        var artSize = IsCompact ? 22 : _o.Layout switch
        {
            MediaLayoutPreset.MinimalHorizontal => 48,
            MediaLayoutPreset.Compact => 60,
            MediaLayoutPreset.WideBanner => 74,
            MediaLayoutPreset.ArtworkFocused => Math.Max(_o.ArtworkSize, 136),
            _ => Math.Clamp(_o.ArtworkSize, 64, 104),
        };
        if (Mode == WidgetPresentation.Workspace)
        {
            artSize = Math.Min(artSize, 72);
        }
        else if (!IsExpanded && !IsLargeCard && !IsCompact)
        {
            artSize = Math.Min(artSize, 62);
        }
        _art.Width = _art.Height = artSize;
        _artContainer.Width = artSize;
        _artContainer.Height = artSize;
        var artRadius = _o.ArtworkShape switch
        {
            ArtworkShape.Circle => artSize / 2,
            ArtworkShape.Square => 6,
            _ => Math.Max(8, artSize * 0.19),
        };
        _art.CornerRadius = new CornerRadius(artRadius);
        _art.Opacity = _o.ArtworkOpacity;
        _artContainer.Visibility = _o.ShowArtwork ? Visibility.Visible : Visibility.Collapsed;
        _artFallback.FontSize = Math.Max(11, artSize * 0.32);

        if (IsCompact)
        {
            _sourceBadge.Visibility = Visibility.Collapsed;
            _content.Children.Add(Ui.Row(6, _artContainer, _bars));
            _content.Padding = new Thickness(0);
            Content = _content;
            return;
        }
        _root.Child = _content;

        var controls = Ui.Row(8, _prev, _play, _next);
        controls.VerticalAlignment = VerticalAlignment.Center;

        var artistLine = Ui.Row(6, _artist, _bars);
        artistLine.VerticalAlignment = VerticalAlignment.Center;
        var info = Ui.Column(2, _title, artistLine, _album, _source);
        info.VerticalAlignment = VerticalAlignment.Center;

        var showSessions = IsExpanded || IsLargeCard;

        if (focused)
        {
            _artContainer.HorizontalAlignment = HorizontalAlignment.Center;
            info.HorizontalAlignment = HorizontalAlignment.Center;
            controls.HorizontalAlignment = HorizontalAlignment.Center;
            _title.TextAlignment = _artist.TextAlignment = TextAlignment.Center;
            var stack = Ui.Column(Ui.S3, _artContainer, info, controls, _timelineSection);
            if (showSessions) stack.Children.Add(CenterH(_sessions));
            _content.Children.Add(stack);
        }
        else if (Mode == WidgetPresentation.Workspace)
        {
            // Workspace card: give artwork + title/artist full width on row 1, transport + wave timeline below.
            var top = new Grid { ColumnSpacing = 12 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(_artContainer, 0);
            Grid.SetColumn(info, 1);
            top.Children.Add(_artContainer);
            top.Children.Add(info);

            controls.HorizontalAlignment = HorizontalAlignment.Center;
            _content.Children.Add(Ui.Column(10, top, controls));
        }
        else
        {
            // Signature immersive horizontal deck: [Artwork+Badge] | [Title + Artist + Bars] | [Prev Play Next]
            // followed directly by [Animated Wave Timeline + 0:31 · Inline Volume · -1:28] — zero wasted vertical space.
            var hero = new Grid { ColumnSpacing = 14 };
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hero.ColumnDefinitions.Add(new ColumnDefinition());
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (_o.ArtworkRight)
            {
                hero.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                hero.ColumnDefinitions[1].Width = GridLength.Auto;
                hero.ColumnDefinitions[2].Width = GridLength.Auto;
                Grid.SetColumn(info, 0);
                Grid.SetColumn(controls, 1);
                Grid.SetColumn(_artContainer, 2);
            }
            else
            {
                Grid.SetColumn(_artContainer, 0);
                Grid.SetColumn(info, 1);
                Grid.SetColumn(controls, 2);
            }
            hero.Children.Add(_artContainer);
            hero.Children.Add(info);
            hero.Children.Add(controls);

            var stack = Ui.Column(12, hero, _timelineSection);
            if (showSessions)
            {
                stack.Children.Add(CenterH(_sessions));
            }
            _content.Children.Add(stack);
        }

        _content.Padding = new Thickness(IsExpanded ? 4 : 0);
        if (_o.Layout == MediaLayoutPreset.Glass)
        {
            _root.Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(22, 255, 255, 255));
            _root.BorderBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(36, 255, 255, 255));
            _root.BorderThickness = new Thickness(1);
            _root.Padding = new Thickness(12);
        }
        Content = Ui.Column(0, _empty, _root);
        if (Mode == WidgetPresentation.Workspace && Config.Appearance.ShowLabel)
        {
            ((StackPanel)Content).Children.Insert(0, Header());
            ((StackPanel)Content).Spacing = Ui.S2;
        }
    }

    private static FrameworkElement CenterH(FrameworkElement e)
    {
        e.HorizontalAlignment = HorizontalAlignment.Center;
        return e;
    }

    private MediaSessionInfo? Session => Ctx.Simulated
        ? new("demo", "demo", "Sample player", "Lightfall", "Midnight Synth", "Prism Sessions", PlaybackStatus.Playing,
            TimeSpan.FromSeconds(31), TimeSpan.FromSeconds(119), true, true, true, true)
        : Ctx.S.Media?.CurrentSession;

    private void UpdatePosition()
    {
        if (_seeking || Session is not { Duration: { } d } s)
        {
            return;
        }
        var pos = s.EstimatedPosition(DateTimeOffset.UtcNow);
        if (pos is not { } p)
        {
            return;
        }
        var max = Math.Max(1, d.TotalSeconds);
        var val = Math.Clamp(p.TotalSeconds, 0, max);
        _seek.Value = val;
        _elapsed.Text = Time(p);
        _total.Text = "−" + Time(p < d ? d - p : TimeSpan.Zero);
        var fraction = Math.Clamp(val / max, 0, 1);
        _waveTrack.SetProgress(fraction);

        if (_progress.Children.Count > 0 && d.TotalSeconds > 0)
        {
            var count = _progress.Children.Count;
            for (var i = 0; i < count; i++)
            {
                var segment = (Border)_progress.Children[i];
                segment.Width = count == 1 ? _progress.ActualWidth * fraction : 5;
                segment.Opacity = i <= fraction * count ? 1 : 0.24;
            }
        }
    }

    private void RefreshSessions(IMediaSessionService media)
    {
        var sessions = media.Sessions;
        _sessions.Visibility = sessions.Count > 1 || media.PreferredSessionId != null ? Visibility.Visible : Visibility.Collapsed;
        if (_sessions.Visibility == Visibility.Collapsed)
        {
            return;
        }
        var active = media.CurrentSession;
        var prefix = media.PreferredSessionId is null ? "Auto · " : string.Empty;
        _sessionsLabel.Text = active is not null ? $"{prefix}{active.SourceAppName}" : "Automatic source";
        ToolTipService.SetToolTip(_sessions, $"{sessions.Count} media source(s) available — click to switch");
    }

    private void ShowSessionsFlyout()
    {
        if (Ctx.Preview || Ctx.S.Media is not { } media)
        {
            return;
        }
        var flyout = new MenuFlyout { ShouldConstrainToRootBounds = false };
        var auto = new ToggleMenuFlyoutItem { Text = "Automatic (prefer playing)", IsChecked = media.PreferredSessionId is null };
        auto.Click += (_, _) => Act("session:");
        flyout.Items.Add(auto);
        flyout.Items.Add(new MenuFlyoutSeparator());
        foreach (var x in media.Sessions)
        {
            var tag = x.SessionId;
            var label = $"{x.SourceAppName} · {(string.IsNullOrWhiteSpace(x.Title) ? (x.IsVideo ? "Video" : "Media") : x.Title)}";
            var item = new ToggleMenuFlyoutItem { Text = label, IsChecked = x.SessionId == media.PreferredSessionId };
            item.Click += (_, _) => Act("session:" + tag);
            flyout.Items.Add(item);
        }
        Ctx.Interacting?.Invoke(true);
        flyout.Closed += (_, _) => Ctx.Interacting?.Invoke(false);
        flyout.ShowAt(_sessions);
    }

    private void RefreshVolume()
    {
        if (_volumeDragging || Ctx.S.Audio is not { IsSupported: true } audio)
        {
            return;
        }
        ((FontIcon)_muteBtn.Content).Glyph = audio.State.IsMuted ? "\uE74F" : "\uE767";
        _volume.Value = Math.Round(audio.State.Level * 100);
    }

    private async Task RefreshArtworkAsync()
    {
        var track = Ctx.S.Media?.CurrentSession?.TrackKey;
        var key = Ctx.LatestArtwork is { } latest
            ? (latest.TrackKey == track ? latest.ArtworkKey : null)
            : Ctx.S.Scheduler.Current.All.FirstOrDefault(a => a.Id == MediaModule.ActivityId && a.Title == Ctx.S.Media?.CurrentSession?.Title)?.ArtworkKey;
        if (key == _shownArtKey && (key is null || _artImage.Source is not null))
        {
            return;
        }
        _shownArtKey = key;
        _artImage.Source = null;
        _artImage.Opacity = 0;
        _artFallback.Visibility = Visibility.Visible;
        if (_o.Layout != MediaLayoutPreset.Glass) _root.Background = null;
        var image = key is null ? null : await Ctx.ArtworkAsync(key);
        if (key != _shownArtKey || track != Ctx.S.Media?.CurrentSession?.TrackKey)
        {
            return;
        }
        _artImage.Source = image;
        _artImage.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        _artFallback.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;

        if (image is not null)
        {
            if (Ctx.ReducedMotion)
            {
                _artImage.Opacity = 1;
            }
            else
            {
                var fade = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(220) };
                Storyboard.SetTarget(fade, _artImage);
                Storyboard.SetTargetProperty(fade, "Opacity");
                var sb = new Storyboard();
                sb.Children.Add(fade);
                sb.Begin();
            }
        }

        if (key is not null && Ctx.ArtworkAccents.GetValueOrDefault(key) is { } c)
        {
            ApplyArtworkAccent(c);
        }
        else
        {
            ResetAccent();
        }
        Ctx.ContentChanged?.Invoke();
    }

    private void ApplyArtworkAccent(ColorToken raw)
    {
        if (_o.Layout == MediaLayoutPreset.Monochrome) return;
        var legible = ThemeCatalog.LegibleAccent(raw, P.Tokens.Surface);
        var textBrush = ColorToken.ContrastRatio(legible, P.Tokens.Surface) >= 4.5 ? UiPalette.B(legible) : P.TextSecondary;
        var brush = UiPalette.B(legible);
        _activeAccent = brush;
        _artist.Foreground = textBrush;
        _play.Background = brush;
        _sourceBadge.Background = brush;
        _waveTrack.SetAccent(brush);
        _bars.SetColor(brush);
        _seek.Foreground = brush;
        _volume.Foreground = brush;

        if (_o.ArtworkBackground && !IsCompact && _o.Layout != MediaLayoutPreset.Glass)
        {
            var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            bg.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(46, legible.R, legible.G, legible.B), Offset = 0 });
            bg.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(14, legible.R, legible.G, legible.B), Offset = 0.55 });
            bg.GradientStops.Add(new GradientStop { Color = global::Windows.UI.Color.FromArgb(0, legible.R, legible.G, legible.B), Offset = 1 });
            _root.Background = bg;
            _root.Padding = new Thickness(IsExpanded ? 10 : 8);
        }
    }

    private void ResetAccent()
    {
        _activeAccent = _o.Layout == MediaLayoutPreset.Monochrome ? P.Text : AccentBrush;
        _artist.Foreground = P.TextSecondary;
        _play.Background = _activeAccent;
        _sourceBadge.Background = _activeAccent;
        _waveTrack.SetAccent(_activeAccent);
        _bars.SetColor(_activeAccent);
    }

    private static Grid BuildSampleCover()
    {
        var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        grad.GradientStops.Add(new GradientStop { Offset = 0.0, Color = global::Windows.UI.Color.FromArgb(255, 0xEC, 0x48, 0x99) });
        grad.GradientStops.Add(new GradientStop { Offset = 0.55, Color = global::Windows.UI.Color.FromArgb(255, 0x8B, 0x5C, 0xF6) });
        grad.GradientStops.Add(new GradientStop { Offset = 1.0, Color = global::Windows.UI.Color.FromArgb(255, 0x31, 0x2E, 0x81) });

        var sun = new Ellipse
        {
            Width = 38,
            Height = 38,
            Fill = new SolidColorBrush(global::Windows.UI.Color.FromArgb(240, 0xFD, 0xE0, 0x47)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var bars = new StackPanel { Spacing = 2.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        for (var i = 0; i < 3; i++)
        {
            bars.Children.Add(new Border { Width = 38 - (i * 6), Height = 2.5, Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(210, 0x4C, 0x1D, 0x95)) });
        }
        return new Grid { Background = grad, Children = { sun, bars } };
    }

    private void EndSeek()
    {
        if (!_seeking)
        {
            return;
        }
        _seeking = false;
        Ctx.Interacting?.Invoke(false);
        Act("seek:" + _seek.Value.ToString("0", CultureInfo.InvariantCulture));
    }

    private void Act(string action)
    {
        if (!Ctx.Preview) _ = Ctx.S.Modules.ExecuteActionAsync(MediaModule.Id, MediaModule.ActivityId, action, CancellationToken.None);
    }

    private static void StyleText(TextBlock t, double size, Brush brush, FontWeight weight, int maxLines)
    {
        t.FontSize = size;
        t.Foreground = brush;
        t.FontWeight = weight;
        t.MaxLines = maxLines;
        t.TextWrapping = maxLines > 1 ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
    }

    internal static string Time(TimeSpan t) => t.TotalHours >= 1
        ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}

/// <summary>
/// Decorative sinusoidal wave playback timeline with glowing playhead pill and calm paused state.
/// Runs its lightweight phase timer ONLY while loaded, playing, and animations are allowed.
/// </summary>
internal sealed partial class WaveformTimeline : Grid
{
    private readonly Canvas _canvas = new() { Height = 18, IsHitTestVisible = false };
    private readonly Polyline _wave = new() { StrokeThickness = 2.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Line _restTrack = new() { StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0.28 };
    private readonly Border _playhead = new() { Width = 4.5, Height = 14, CornerRadius = new CornerRadius(2.25), Background = new SolidColorBrush(Microsoft.UI.Colors.White) };
    private readonly DispatcherQueueTimer _timer;
    private double _progress = 0.28;
    private double _phase;
    private bool _playing;
    private bool _animate;

    public WaveformTimeline(DispatcherQueue dq, Brush accent, Brush trackBrush)
    {
        Height = 18;
        IsHitTestVisible = false;
        _wave.Stroke = accent;
        _restTrack.Stroke = trackBrush;
        _canvas.Children.Add(_restTrack);
        _canvas.Children.Add(_wave);
        _canvas.Children.Add(_playhead);
        Children.Add(_canvas);

        _timer = dq.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(55);
        _timer.Tick += (_, _) =>
        {
            _phase += 0.36;
            if (_phase > Math.PI * 200) _phase = 0;
            Redraw();
        };

        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => SyncTimer();
        Unloaded += (_, _) => _timer.Stop();
    }

    public void SetAccent(Brush accent) => _wave.Stroke = accent;

    public void SetProgress(double progress)
    {
        _progress = Math.Clamp(progress, 0.0, 1.0);
        Redraw();
    }

    public void SetState(bool playing, bool animate)
    {
        _playing = playing;
        _animate = animate;
        SyncTimer();
        Redraw();
    }

    private void SyncTimer()
    {
        if (IsLoaded && _playing && _animate)
        {
            if (!_timer.IsRunning) _timer.Start();
        }
        else if (_timer.IsRunning)
        {
            _timer.Stop();
        }
    }

    private void Redraw()
    {
        var w = ActualWidth > 10 ? ActualWidth : 320;
        const double cy = 9.0;
        var splitX = Math.Clamp(w * _progress, 2, Math.Max(2, w - 3));
        var amp = _playing ? (_animate ? 3.2 : 2.0) : 0.9;

        _wave.Points.Clear();
        const double step = 3.0;
        for (double x = 0; x <= splitX; x += step)
        {
            // Taper amplitude gently right next to the playhead and left edge
            var edgeTaper = Math.Min(1.0, Math.Min(x / 10.0, (splitX - x + 2.0) / 10.0));
            var y = cy + (Math.Sin((x * 0.24) - _phase) * amp * edgeTaper);
            _wave.Points.Add(new Point(x, y));
        }
        _wave.Points.Add(new Point(splitX, cy));

        _restTrack.X1 = Math.Min(w, splitX + 5);
        _restTrack.Y1 = cy;
        _restTrack.X2 = w;
        _restTrack.Y2 = cy;

        Canvas.SetLeft(_playhead, splitX - 2.25);
        Canvas.SetTop(_playhead, cy - 7);
    }
}
