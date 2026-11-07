// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLook program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.

using QuickLook.Common.ExtensionMethods;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace QuickLook.Plugin.ImageViewer.AnimatedImage;

public class AnimatedImage : Image, IDisposable
{
    // List<Pair<formats, type>>
    public static List<KeyValuePair<string[], Type>> Providers = [];

    private readonly CancellationTokenSource _cts = new();
    private readonly CancellationToken _token;
    private AnimationProvider _animation;
    private bool _disposing;

    public AnimatedImage()
    {
        _token = _cts.Token;
    }

    public void Dispose()
    {
        _disposing = true;

        _cts.Cancel();

        BeginAnimation(AnimationFrameIndexProperty, null);
        Source = null;

        _animation?.Dispose();
        _animation = null;

        _cts.Dispose();
    }

    public event EventHandler ImageLoaded;

    public event EventHandler<Exception> AnimationFailed;

    public event EventHandler DoZoomToFit;

    private static AnimationProvider InitAnimationProvider(Uri path, MetaProvider meta, ContextObject contextObject,
        CancellationToken cancellationToken)
    {
        var ext = Path.GetExtension(path.LocalPath).ToLower();
        var type = Providers.First(p => p.Key.Contains(ext) || p.Key.Contains("*")).Value;

        var provider = type.CreateInstance<AnimationProvider>(path, meta, contextObject);
        provider.CancellationToken = cancellationToken;

        return provider;
    }

    public static readonly DependencyProperty AnimationFrameIndexProperty =
        DependencyProperty.Register(nameof(AnimationFrameIndex), typeof(int), typeof(AnimatedImage),
            new UIPropertyMetadata(-1, AnimationFrameIndexChanged));

    public static readonly DependencyProperty AnimationUriProperty =
        DependencyProperty.Register(nameof(AnimationUri), typeof(Uri), typeof(AnimatedImage),
            new UIPropertyMetadata(null, AnimationUriChanged));

    public static readonly DependencyProperty MetaProperty =
        DependencyProperty.Register(nameof(Meta), typeof(MetaProvider), typeof(AnimatedImage));

    public static readonly DependencyProperty ContextObjectProperty =
        DependencyProperty.Register(nameof(ContextObject), typeof(ContextObject), typeof(AnimatedImage));

    public int AnimationFrameIndex
    {
        get => (int)GetValue(AnimationFrameIndexProperty);
        set => SetValue(AnimationFrameIndexProperty, value);
    }

    public Uri AnimationUri
    {
        get => (Uri)GetValue(AnimationUriProperty);
        set => SetValue(AnimationUriProperty, value);
    }

    public MetaProvider Meta
    {
        private get => (MetaProvider)GetValue(MetaProperty);
        set => SetValue(MetaProperty, value);
    }

    public ContextObject ContextObject
    {
        private get => (ContextObject)GetValue(ContextObjectProperty);
        set => SetValue(ContextObjectProperty, value);
    }

    private static void AnimationUriChanged(DependencyObject obj, DependencyPropertyChangedEventArgs ev)
    {
        if (obj is not AnimatedImage instance)
            return;

        // New URI: stop any previous animation before starting a fresh load.
        instance.BeginAnimation(AnimationFrameIndexProperty, null);

        instance._animation = InitAnimationProvider((Uri)ev.NewValue, instance.Meta, instance.ContextObject,
            instance._token);
        ShowThumbnailAndStartAnimation(instance);
    }

    private static void ShowThumbnailAndStartAnimation(AnimatedImage instance)
    {
        var task = instance._animation.GetThumbnail(instance.ContextObject.PreferredSize);
        if (task == null) return;

        task.ContinueWith(_ => instance.Dispatcher.Invoke(() =>
        {
            if (instance._disposing)
                return;

            if (_.IsFaulted)
            {
                // Thumbnail failed hard — still try full render; only surface error if that also fails.
                StartAnimationDelayed(instance);
                return;
            }

            if (_.Result != null)
            {
                instance.Source = _.Result;
                instance.DoZoomToFit?.Invoke(instance, EventArgs.Empty);
                instance.ImageLoaded?.Invoke(instance, EventArgs.Empty);
            }
            StartAnimationDelayed(instance);
        }));
        task.Start();
    }

    /// <summary>
    /// Delays the first full-resolution frame slightly so switching through files does not
    /// start an expensive decode that is about to be abandoned.
    /// </summary>
    private static async void StartAnimationDelayed(AnimatedImage instance)
    {
        try
        {
            var delay = SettingHelper.Get("PreviewRenderDelayMs", 200, "QuickLook.Plugin.ImageViewer");
            if (delay > 0)
                await Task.Delay(delay, instance._token).ConfigureAwait(true);

            if (instance._disposing || instance._token.IsCancellationRequested)
                return;

            var animator = instance._animation?.Animator;
            if (animator == null)
            {
                if (instance.Source == null)
                {
                    instance.AnimationFailed?.Invoke(instance,
                        new Exception("Failed to load image: decoder initialization failed."));
                }
                return;
            }

            instance.BeginAnimation(AnimationFrameIndexProperty, animator);
        }
        catch (OperationCanceledException)
        {
            // Preview was closed or switched while waiting
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
        }
    }

    private static void AnimationFrameIndexChanged(DependencyObject obj, DependencyPropertyChangedEventArgs ev)
    {
        if (obj is not AnimatedImage instance)
            return;

        if (instance._disposing || instance._token.IsCancellationRequested)
            return;

        var task = instance._animation.GetRenderedFrame((int)ev.NewValue);

        task.ContinueWith(_ => instance.Dispatcher.Invoke(() =>
        {
            if (instance._disposing || instance._token.IsCancellationRequested)
                return;

            var firstLoad = instance.Source == null;

            if (_.IsFaulted)
            {
                if (firstLoad)
                {
                    var error = _.Exception?.GetBaseException()
                                ?? new Exception("Failed to load image.");
                    instance.AnimationFailed?.Invoke(instance, error);
                }
                return;
            }

            if (_.Result != null)
                instance.Source = _.Result;

            if (firstLoad)
            {
                if (_.Result == null)
                {
                    instance.AnimationFailed?.Invoke(instance,
                        new Exception("Failed to load image: decoder returned no frame."));
                    return;
                }

                instance.DoZoomToFit?.Invoke(instance, EventArgs.Empty);
                instance.ImageLoaded?.Invoke(instance, EventArgs.Empty);
            }
        }));
        task.Start();
    }
}
