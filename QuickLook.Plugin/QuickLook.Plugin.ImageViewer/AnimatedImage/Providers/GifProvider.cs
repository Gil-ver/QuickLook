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
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Size = System.Windows.Size;

namespace QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;

internal class GifProvider : AnimationProvider
{
    private readonly int FRAME_DELAY_TAG = 0x5100;
    private readonly int LOOP_COUNT_TAG = 20737;

    private Stream _stream;
    private Bitmap _bitmap;
    private BitmapSource _frame;
    private bool _isPlaying;
    private NativeProvider _nativeProvider;

    private int[] _frameDelays; // in millisecond
    private int _frameCount;
    private int _frameIndex = 0;
    private int _maxLoopCount; // 0 - infinite loop
    private int _loopIndex = 0;

    private readonly TimeSpan _minTickTimeInMillisecond = TimeSpan.FromMilliseconds(20);
    private readonly object _syncRoot = new();
    private readonly object _initLock = new();
    private bool _initialized;
    private bool _initializeFailed;

    public GifProvider(Uri path, MetaProvider meta, ContextObject contextObject) : base(path, meta, contextObject)
    {
    }

    /// <summary>
    /// Decoding a large GIF can take a while, so it is done on the first background request
    /// instead of in the constructor (which runs on the UI thread).
    /// </summary>
    private void EnsureInitialized()
    {
        if (_initialized)
            return;

        lock (_initLock)
        {
            if (_initialized)
                return;

            _initialized = true;

            try
            {
                ThrowIfCancellationRequested();

                using (var image = Image.FromFile(Path.LocalPath))
                {
                    if (!ImageAnimator.CanAnimate(image))
                    {
                        _nativeProvider = new NativeProvider(Path, Meta, ContextObject)
                        {
                            CancellationToken = CancellationToken,
                        };
                        Animator = _nativeProvider.Animator;
                        Animator?.Freeze();
                        return;
                    }
                }

                ThrowIfCancellationRequested();

                _stream = new FileStream(Path.LocalPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                _bitmap = new Bitmap(_stream);

                _bitmap.SetResolution(DisplayDeviceHelper.DefaultDpi * DisplayDeviceHelper.GetCurrentScaleFactor().Horizontal,
                    DisplayDeviceHelper.DefaultDpi * DisplayDeviceHelper.GetCurrentScaleFactor().Vertical);

                var animator = new Int32AnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };

                _frameCount = _bitmap.GetFrameCount(FrameDimension.Time);
                _maxLoopCount = BitConverter.ToInt16(_bitmap.GetPropertyItem(LOOP_COUNT_TAG).Value, 0);

                var frameDelayData = _bitmap.GetPropertyItem(FRAME_DELAY_TAG)?.Value;
                _frameDelays = new int[_frameCount];

                for (int i = 0; i < _frameCount; i++)
                {
                    ThrowIfCancellationRequested();

                    _frameDelays[i] = BitConverter.ToInt32(frameDelayData, i * 4) * 10;

                    // The current architecture only requires 3 frames,
                    // and subsequent frames are triggered by a background thread
                    // animator.KeyFrames.Add(new LinearInt32KeyFrame(i, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(_frameDelays[i]))));
                }

                animator.KeyFrames.Add(new DiscreteInt32KeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(0))));
                animator.KeyFrames.Add(new DiscreteInt32KeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(10))));
                animator.KeyFrames.Add(new DiscreteInt32KeyFrame(2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(20))));
                animator.Freeze();

                Animator = animator;
            }
            catch (OperationCanceledException)
            {
                // Preview was closed or switched while initializing
            }
            catch (Exception e)
            {
                _initializeFailed = true;
                ProcessHelper.WriteLog(e.ToString());
            }
        }
    }

    public override void Dispose()
    {
        _isPlaying = false;

        _nativeProvider?.Dispose();
        _nativeProvider = null;

        try
        {
            lock (_syncRoot)
            {
                _bitmap?.Dispose();
                _bitmap = null;

                _stream?.Dispose();
                _stream = null;

                _frameDelays = null;
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }

        _frame = null;
    }

    public override Task<BitmapSource> GetThumbnail(Size renderSize)
    {
        return new Task<BitmapSource>(() =>
        {
            try
            {
                EnsureInitialized();

                ThrowIfCancellationRequested();

                if (_initializeFailed)
                    return null;

                if (_nativeProvider != null)
                {
                    var task = _nativeProvider.GetThumbnail(renderSize);
                    task.Start();
                    return task.Result;
                }

                lock (_syncRoot)
                {
                    if (_bitmap == null)
                        return _frame;

                    _frame = _bitmap.ToBitmapSource();
                    return _frame;
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception e)
            {
                ProcessHelper.WriteLog(e.ToString());
                return null;
            }
        });
    }

    public override Task<BitmapSource> GetRenderedFrame(int index)
    {
        return new Task<BitmapSource>(() =>
        {
            try
            {
                EnsureInitialized();

                ThrowIfCancellationRequested();

                if (_initializeFailed)
                    return null;

                if (_nativeProvider != null)
                {
                    var task = _nativeProvider.GetRenderedFrame(index);
                    task.Start();
                    return task.Result;
                }

                if (!_isPlaying)
                {
                    _isPlaying = true;

                    BeginAnimateBackground();
                }

                return _frame;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception e)
            {
                ProcessHelper.WriteLog(e.ToString());
                return null;
            }
        });
    }

    private void BeginAnimateBackground()
    {
        var _thHeartBeat = new Thread(HandleThreadHeartBeatTicked)
        {
            IsBackground = true,
            Name = "heartbeat - ImageAnimator"
        };
        _thHeartBeat.Start();
    }

    /// <summary>
    /// Given a delay amount, return either the minimum tick or delay, whichever is greater.
    /// </summary>
    /// <returns> the time to sleep during a tick in milliseconds </returns>
    private TimeSpan GetSleepAmountInMilliseconds(TimeSpan delay)
    {
        if (delay > _minTickTimeInMillisecond)
        {
            return delay;
        }

        return _minTickTimeInMillisecond;
    }

    private bool TryGetFrameDelay(int frameIndex, out TimeSpan delay)
    {
        var delays = _frameDelays;
        if (delays == null || frameIndex < 0 || frameIndex >= delays.Length)
        {
            delay = default;
            return false;
        }

        delay = TimeSpan.FromMilliseconds(delays[frameIndex]);
        return true;
    }

    /// <summary>
    /// Process image frame tick.
    /// </summary>
    private void HandleThreadHeartBeatTicked()
    {
        if (!TryGetFrameDelay(_frameIndex, out var initDelay))
            return;

        Thread.Sleep(GetSleepAmountInMilliseconds(initDelay));

        while (_isPlaying)
        {
            try
            {
                if (!UpdateFrame(_frameIndex))
                    return;

                if (!TryGetFrameDelay(_frameIndex, out var frameDelay))
                    return;

                Thread.Sleep(GetSleepAmountInMilliseconds(frameDelay));
            }
            catch (ArgumentException)
            {
                // ignore errors that occur due to the image being disposed
            }
            catch (OutOfMemoryException)
            {
                // also ignore errors that occur due to running out of memory
            }
            catch (ExternalException)
            {
                // ignore
            }
            catch (ObjectDisposedException)
            {
                // image was disposed while updating frames
                return;
            }
            catch (InvalidOperationException)
            {
                // ignore
            }

            if (!_isPlaying)
                return;

            _frameIndex++;
            if (_frameIndex >= _frameCount)
            {
                _frameIndex = 0;
                _loopIndex++;

                if (_maxLoopCount > 0 && _loopIndex >= _maxLoopCount)
                {
                    _isPlaying = false;
                    return;
                }
            }
        }
    }

    private bool UpdateFrame(int frameIndex)
    {
        lock (_syncRoot)
        {
            if (_bitmap == null)
                return false;

            _bitmap.SetActiveTimeFrame(frameIndex);
            _frame = _bitmap.ToBitmapSource();
            return true;
        }
    }
}

file static class BitmapExtensions
{
    /// <summary>
    /// Sets the active frame of the bitmap using <see cref="FrameDimension.Time"/>.
    /// </summary>
    public static void SetActiveTimeFrame(this Bitmap bmp, int frameIndex)
    {
        if (bmp == null || frameIndex < 0) return;

        var frameCount = bmp.GetFrameCount(FrameDimension.Time);

        // Check if frame index is greater than upper limit
        if (frameIndex >= frameCount) return;

        // Set active frame index
        bmp.SelectActiveFrame(FrameDimension.Time, frameIndex);
    }
}
