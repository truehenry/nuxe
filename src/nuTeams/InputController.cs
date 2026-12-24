using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Windows.Devices.Input;
using Windows.UI.Core;
using Windows.UI.Input;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace NuTeams
{
    /// <summary>
    /// Per-surface touch input. Reuses the proven Osmosis test-host gesture pipeline:
    /// raw touch points, pan/fling, two-finger pinch, tap/double-tap and long press.
    /// </summary>
    internal sealed class InputController
    {
        struct TouchState
        {
            public float X;
            public float Y;
            public ulong Timestamp;
        }

        readonly SwapChainPanel surface;
        readonly Func<IntPtr> viewProvider;
        readonly object inputLock = new object();
        readonly Dictionary<uint, TouchState> touches = new Dictionary<uint, TouchState>();

        CoreIndependentInputSource input;
        bool attached;
        volatile bool disposed;

        uint primaryId;
        bool primaryDown;
        bool panActive;
        bool moved;
        bool longPressFired;
        bool tapCandidate;
        float downX, downY, lastPanX, lastPanY;
        ulong downTimestamp;
        ulong lastTapTimestamp;
        float lastTapX, lastTapY;
        bool zoomActive;
        uint zoomId1, zoomId2;
        float pinchStartDistance;
        float lastZoomScale = 1.0f, lastZoomCx, lastZoomCy;
        Timer longPressTimer;

        public Action<IntPtr, float, float> FieldTap;
        public DateTime LastTouchAt = DateTime.MinValue;

        public InputController(SwapChainPanel surface, Func<IntPtr> viewProvider)
        {
            this.surface = surface;
            this.viewProvider = viewProvider;
        }

        public void Attach(bool useIndependentInput = true)
        {
            if (attached || disposed) return;
            attached = true;
            if (!useIndependentInput)
            {
                AttachXamlInput();
                return;
            }
            try
            {
                input = surface.CreateCoreIndependentInputSource(
                    CoreInputDeviceTypes.Touch | CoreInputDeviceTypes.Mouse | CoreInputDeviceTypes.Pen);
                input.PointerPressed += CiiPointerPressed;
                input.PointerMoved += CiiPointerMoved;
                input.PointerReleased += CiiPointerReleased;
                input.PointerCaptureLost += CiiPointerCanceled;
            }
            catch
            {
                AttachXamlInput();
            }
        }

        void AttachXamlInput()
        {
            try
            {
                surface.ManipulationMode = ManipulationModes.None;
                surface.PointerPressed += XamlPointerPressed;
                surface.PointerMoved += XamlPointerMoved;
                surface.PointerReleased += XamlPointerReleased;
                surface.PointerCanceled += XamlPointerCanceled;
                surface.PointerCaptureLost += XamlPointerCanceled;
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            disposed = true;
            if (attached && input == null)
            {
                surface.PointerPressed -= XamlPointerPressed;
                surface.PointerMoved -= XamlPointerMoved;
                surface.PointerReleased -= XamlPointerReleased;
                surface.PointerCanceled -= XamlPointerCanceled;
                surface.PointerCaptureLost -= XamlPointerCanceled;
            }
            try { if (longPressTimer != null) longPressTimer.Dispose(); } catch { }
            longPressTimer = null;
            lock (inputLock)
            {
                touches.Clear();
                primaryDown = false;
                panActive = false;
                zoomActive = false;
                tapCandidate = false;
            }
        }

        void StartLongPressTimer()
        {
            if (longPressTimer == null)
            {
                longPressTimer = new Timer(OnLongPressTimer, null, Timeout.Infinite, Timeout.Infinite);
            }
            longPressTimer.Change(550, Timeout.Infinite);
        }

        void CancelLongPressTimer()
        {
            try { if (longPressTimer != null) longPressTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
        }

        void OnLongPressTimer(object state)
        {
            if (disposed) return;
            lock (inputLock)
            {
                if (disposed || !primaryDown || moved || longPressFired || touches.Count != 1 || !panActive) return;
                IntPtr view = viewProvider();
                if (view == IntPtr.Zero) return;
                longPressFired = true;
                tapCandidate = false;
                Log.Write("input", "long press x=" + ((int)downX) + " y=" + ((int)downY));
                Osmosis.lw_input_pan(view, Osmosis.LW_PHASE_CANCEL, downX, downY, 0, 0, 0);
                panActive = false;
                Osmosis.lw_input_long_press(view, downX, downY);
            }
        }

        void InputPointerPressed(object sender, PointerPoint pt)
        {
            if (disposed) return;
            try
            {
                if (pt.PointerDevice.PointerDeviceType == PointerDeviceType.Mouse && !pt.Properties.IsLeftButtonPressed) return;
                IntPtr view = viewProvider();
                if (view == IntPtr.Zero) return;
                LastTouchAt = DateTime.UtcNow;
                uint id = pt.PointerId;
                ulong ts = pt.Timestamp;
                float x = (float)pt.Position.X;
                float y = (float)pt.Position.Y;
                Log.Write("input", "down x=" + ((int)x) + " y=" + ((int)y) + " id=" + id + " type=" + pt.PointerDevice.PointerDeviceType);
                lock (inputLock)
                {
                    if (disposed) return;
                    touches[id] = new TouchState { X = x, Y = y, Timestamp = ts };
                    Osmosis.lw_input_touch(view, (int)id, Osmosis.LW_PHASE_BEGIN, x, y, ts);
                    if (touches.Count == 1)
                    {
                        primaryId = id;
                        primaryDown = true;
                        panActive = true;
                        zoomActive = false;
                        moved = false;
                        longPressFired = false;
                        tapCandidate = true;
                        downX = x; downY = y; lastPanX = x; lastPanY = y;
                        downTimestamp = ts;
                        Osmosis.lw_input_pan(view, Osmosis.LW_PHASE_BEGIN, x, y, 0, 0, ts);
                        StartLongPressTimer();
                    }
                    else if (touches.Count == 2)
                    {
                        if (panActive)
                        {
                            Osmosis.lw_input_pan(view, Osmosis.LW_PHASE_CANCEL, x, y, 0, 0, ts);
                            panActive = false;
                        }
                        tapCandidate = false;
                        moved = true;
                        CancelLongPressTimer();
                        uint[] ids = touches.Keys.ToArray();
                        zoomId1 = ids[0]; zoomId2 = ids[1];
                        TouchState a = touches[zoomId1];
                        TouchState b = touches[zoomId2];
                        float dx = a.X - b.X, dy = a.Y - b.Y;
                        pinchStartDistance = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (pinchStartDistance < 1f) pinchStartDistance = 1f;
                        lastZoomScale = 1.0f;
                        lastZoomCx = (a.X + b.X) * 0.5f;
                        lastZoomCy = (a.Y + b.Y) * 0.5f;
                        zoomActive = true;
                        Osmosis.lw_input_zoom(view, Osmosis.LW_PHASE_BEGIN, 1.0f, lastZoomCx, lastZoomCy);
                    }
                    else
                    {
                        tapCandidate = false;
                        moved = true;
                        CancelLongPressTimer();
                    }
                }
            }
            catch
            {
            }
        }

        void InputPointerMoved(object sender, PointerPoint pt)
        {
            if (disposed) return;
            try
            {
                IntPtr view = viewProvider();
                if (view == IntPtr.Zero) return;
                LastTouchAt = DateTime.UtcNow;
                uint id = pt.PointerId;
                ulong ts = pt.Timestamp;
                float x = (float)pt.Position.X;
                float y = (float)pt.Position.Y;
                lock (inputLock)
                {
                    if (disposed) return;
                    TouchState old;
                    if (!touches.TryGetValue(id, out old)) return;
                    float dx = x - old.X, dy = y - old.Y;
                    touches[id] = new TouchState { X = x, Y = y, Timestamp = ts };
                    Osmosis.lw_input_touch(view, (int)id, Osmosis.LW_PHASE_UPDATE, x, y, ts);
                    if (touches.Count == 1 && panActive)
                    {
                        float mdx = x - downX, mdy = y - downY;
                        if (!moved && (mdx * mdx + mdy * mdy) > 100f)
                        {
                            moved = true;
                            tapCandidate = false;
                            CancelLongPressTimer();
                        }
                        Osmosis.lw_input_pan(view, Osmosis.LW_PHASE_UPDATE, x, y, dx, dy, ts);
                        lastPanX = x; lastPanY = y;
                    }
                    else if (touches.Count >= 2 && zoomActive)
                    {
                        TouchState a, b;
                        if (touches.TryGetValue(zoomId1, out a) && touches.TryGetValue(zoomId2, out b))
                        {
                            float zdx = a.X - b.X, zdy = a.Y - b.Y;
                            float dist = (float)Math.Sqrt(zdx * zdx + zdy * zdy);
                            float scale = dist / pinchStartDistance;
                            if (scale < 0.05f) scale = 0.05f;
                            lastZoomScale = scale;
                            lastZoomCx = (a.X + b.X) * 0.5f;
                            lastZoomCy = (a.Y + b.Y) * 0.5f;
                            Osmosis.lw_input_zoom(view, Osmosis.LW_PHASE_UPDATE, scale, lastZoomCx, lastZoomCy);
                        }
                    }
                }
            }
            catch
            {
            }
        }

        void InputPointerReleased(object sender, PointerPoint pt)
        {
            if (disposed) return;
            try
            {
                IntPtr view = viewProvider();
                if (view == IntPtr.Zero) return;
                LastTouchAt = DateTime.UtcNow;
                uint id = pt.PointerId;
                ulong ts = pt.Timestamp;
                float x = (float)pt.Position.X;
                float y = (float)pt.Position.Y;
                lock (inputLock)
                {
                    if (disposed) return;
                    TouchState old;
                    if (!touches.TryGetValue(id, out old)) return;
                    touches.Remove(id);
                    Osmosis.lw_input_touch(view, (int)id, Osmosis.LW_PHASE_END, x, y, ts);
                    if (zoomActive)
                    {
                        if (touches.Count < 2)
                        {
                            Osmosis.lw_input_zoom(view, Osmosis.LW_PHASE_END, lastZoomScale, lastZoomCx, lastZoomCy);
                            zoomActive = false;
                        }
                        tapCandidate = false;
                    }
                    else if (panActive && id == primaryId)
                    {
                        Osmosis.lw_input_pan(view, Osmosis.LW_PHASE_END, x, y, x - lastPanX, y - lastPanY, ts);
                        panActive = false;
                        primaryDown = false;
                        CancelLongPressTimer();
                        if (tapCandidate && !moved && !longPressFired)
                        {
                            FieldTap?.Invoke(view, x, y);
                            ulong tapTs = ts;
                            bool isDouble = lastTapTimestamp != 0 && tapTs >= lastTapTimestamp && (tapTs - lastTapTimestamp) < 400000 &&
                                (x - lastTapX) * (x - lastTapX) + (y - lastTapY) * (y - lastTapY) < 1600f;
                            if (isDouble)
                            {
                                Log.Write("input", "double tap x=" + ((int)x) + " y=" + ((int)y));
                                Osmosis.lw_input_double_tap(view, x, y);
                                lastTapTimestamp = 0;
                            }
                            else
                            {
                                Log.Write("input", "tap x=" + ((int)x) + " y=" + ((int)y) + " ts=" + ts);
                                Osmosis.lw_input_tap(view, x, y, ts);
                                lastTapTimestamp = tapTs; lastTapX = x; lastTapY = y;
                            }
                        }
                        else if (moved)
                        {
                            Log.Write("input", "up after move x=" + ((int)x) + " y=" + ((int)y));
                        }
                    }
                    else if (touches.Count == 0)
                    {
                        primaryDown = false;
                        CancelLongPressTimer();
                    }
                }
            }
            catch
            {
            }
        }

        void InputPointerCanceled(object sender, PointerPoint pt)
        {
            if (disposed) return;
            try
            {
                IntPtr view = viewProvider();
                if (view == IntPtr.Zero) return;
                LastTouchAt = DateTime.UtcNow;
                uint id = pt.PointerId;
                ulong ts = pt.Timestamp;
                float x = (float)pt.Position.X;
                float y = (float)pt.Position.Y;
                lock (inputLock)
                {
                    if (disposed) return;
                    if (!touches.ContainsKey(id)) return;
                    touches.Remove(id);
                    Osmosis.lw_input_touch(view, (int)id, Osmosis.LW_PHASE_CANCEL, x, y, ts);
                    if (zoomActive)
                    {
                        Osmosis.lw_input_zoom(view, Osmosis.LW_PHASE_CANCEL, lastZoomScale, lastZoomCx, lastZoomCy);
                        zoomActive = false;
                    }
                    if (panActive)
                    {
                        Osmosis.lw_input_pan(view, Osmosis.LW_PHASE_CANCEL, x, y, 0, 0, ts);
                        panActive = false;
                    }
                    if (touches.Count == 0)
                    {
                        primaryDown = false;
                        tapCandidate = false;
                        CancelLongPressTimer();
                    }
                }
            }
            catch
            {
            }
        }

        void CiiPointerPressed(object sender, PointerEventArgs e) { InputPointerPressed(sender, e.CurrentPoint); }
        void CiiPointerMoved(object sender, PointerEventArgs e) { InputPointerMoved(sender, e.CurrentPoint); }
        void CiiPointerReleased(object sender, PointerEventArgs e) { InputPointerReleased(sender, e.CurrentPoint); }
        void CiiPointerCanceled(object sender, PointerEventArgs e) { InputPointerCanceled(sender, e.CurrentPoint); }

        void XamlPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            try { surface.CapturePointer(e.Pointer); } catch { }
            InputPointerPressed(sender, e.GetCurrentPoint(surface));
        }

        void XamlPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            InputPointerMoved(sender, e.GetCurrentPoint(surface));
        }

        void XamlPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            InputPointerReleased(sender, e.GetCurrentPoint(surface));
            try { surface.ReleasePointerCapture(e.Pointer); } catch { }
        }

        void XamlPointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            InputPointerCanceled(sender, e.GetCurrentPoint(surface));
        }
    }
}
