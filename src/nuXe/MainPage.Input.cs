using System;
using System.Threading.Tasks;
using Windows.System;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace NuXe
{
    public sealed partial class MainPage
    {
        ViewHost inputHost;
        int currentFieldKind;
        int currentEnterAction;
        bool engineFieldFocused;
        bool updatingInput;
        bool suppressBlurNotify;
        string uiText = "";
        uint inputSequence;
        DateTime inputScrollUntil = DateTime.MinValue;
        DateTime nextInputScrollAt = DateTime.MinValue;
        bool inputPaneSetup;
        int fieldEpoch;
        int keyboardRequest;
        Windows.Foundation.Rect fieldBounds;

        void QueueFieldTap(IntPtr view, float x, float y)
        {
            // The independent input thread must not touch XAML. WebKit may already
            // have focused the field on pointer-down, so a second tap emits no focus.
            uiActions.Enqueue(() =>
            {
                if (!engineFieldFocused || inputHost == null || inputHost.View != view) return;
                if (!fieldBounds.Contains(new Windows.Foundation.Point(x, y))) return;
                var ignored = RestoreKeyboardAsync(fieldEpoch);
            });
        }

        async Task RestoreKeyboardAsync(int epoch)
        {
            int request = ++keyboardRequest;
            try
            {
                // Allow the pointer release and any pending pane dismissal to finish.
                foreach (int delay in new[] { 100, 250 })
                {
                    await Task.Delay(delay);
                    if (request != keyboardRequest || epoch != fieldEpoch || !engineFieldFocused ||
                        inputHost == null || inputHost.View == IntPtr.Zero || !HiddenInput.IsEnabled ||
                        inputHost != (popups.Count == 0 ? main : popups[popups.Count - 1])) return;
                    if (HiddenInput.FocusState == FocusState.Unfocused)
                    {
                        suppressBlurNotify = true;
                        try { HiddenInput.Focus(FocusState.Programmatic); }
                        finally { suppressBlurNotify = false; }
                    }
                    var pane = InputPane.GetForCurrentView();
                    if (pane.Visible && HiddenInput.FocusState != FocusState.Unfocused) return;
                    bool accepted = pane.TryShow();
                    Log.Write("input", "keyboard request accepted=" + accepted + " popup=" + inputHost.IsPopup);
                }
            }
            catch (Exception ex) { Log.Write("input", "keyboard request failed " + ex.HResult); }
        }

        // X's pages often blur and refocus the same input within one tap (React/JetFuel
        // re-renders, label forwarding the click). Hiding the hidden TextBox immediately on
        // the blur event tears down the keyboard and the stale InputPane.Hiding / LostFocus
        // callbacks then blur the freshly focused field in the engine. Debounce the hide and
        // ignore the callbacks caused by our own programmatic hide.
        DateTime hideInputAt = DateTime.MinValue;
        DateTime programmaticHideAt = DateTime.MinValue;
        int programmaticHides;
        const int HideInputDelayMs = 350;
        const int ProgrammaticHideWindowMs = 2000;

        void SetupInputPane()
        {
            if (inputPaneSetup) return;
            inputPaneSetup = true;
            try
            {
                var inputPane = InputPane.GetForCurrentView();
                inputPane.Showing += (s, a) =>
                {
                    DateTime now = DateTime.UtcNow;
                    inputScrollUntil = now.AddMilliseconds(1100);
                    nextInputScrollAt = now;
                    Log.Write("input", "pane showing occluded=" + a.OccludedRect + " fieldFocused=" + engineFieldFocused);
                };
                inputPane.Hiding += (s, a) =>
                {
                    DateTime now = DateTime.UtcNow;
                    double sinceHide = (now - programmaticHideAt).TotalMilliseconds;
                    if (sinceHide > ProgrammaticHideWindowMs) programmaticHides = 0;
                    Log.Write("input", "pane hiding fieldFocused=" + engineFieldFocused +
                        " programmaticHides=" + programmaticHides + " sinceHide=" + ((int)sinceHide));
                    if (programmaticHides > 0)
                    {
                        programmaticHides--;
                        return;
                    }
                    if (engineFieldFocused && inputHost != null && inputHost.View != IntPtr.Zero)
                    {
                        double sinceTouch = inputHost.Input == null ? 99999 : (now - inputHost.Input.LastTouchAt).TotalMilliseconds;
                        if (sinceTouch < 700)
                        {
                            // A page tap made the hidden TextBox lose focus and the OS started
                            // hiding the keyboard even though X's field is still focused. Keep
                            // the engine field focused and bring the input back.
                            Log.Write("input", "pane hiding after page touch (" + ((int)sinceTouch) + "ms): keep field, refocus");
                            var ignored = RestoreKeyboardAsync(fieldEpoch);
                            return;
                        }
                        // The user dismissed the keyboard (Back / system gesture): tell the engine
                        // the field lost focus so its state matches the hidden keyboard.
                        Log.Write("input", "keyboard dismissed by user: blur engine field");
                        engineFieldFocused = false;
                        hideInputAt = DateTime.MinValue;
                        DisableHiddenInput(false);
                        try { Osmosis.lw_text_blur(inputHost.View); } catch { }
                    }
                };
            }
            catch { }
        }

        static InputScope MakeInputScope(int kind)
        {
            InputScopeNameValue value = InputScopeNameValue.Default;
            switch (kind)
            {
                case Osmosis.LW_FIELD_URL: value = InputScopeNameValue.Url; break;
                case Osmosis.LW_FIELD_EMAIL: value = InputScopeNameValue.EmailSmtpAddress; break;
                case Osmosis.LW_FIELD_NUMBER: value = InputScopeNameValue.Number; break;
                case Osmosis.LW_FIELD_PHONE: value = InputScopeNameValue.TelephoneNumber; break;
                case Osmosis.LW_FIELD_PASSWORD: value = InputScopeNameValue.Password; break;
                case Osmosis.LW_FIELD_SEARCH: value = InputScopeNameValue.Search; break;
                case Osmosis.LW_FIELD_MULTILINE: value = InputScopeNameValue.Default; break;
            }
            var scope = new InputScope();
            scope.Names.Add(new InputScopeName(value));
            return scope;
        }

        void DisableHiddenInput(bool expectHideEvent)
        {
            if (!HiddenInput.IsEnabled) return;
            if (expectHideEvent && HiddenInput.FocusState != FocusState.Unfocused)
            {
                programmaticHides++;
                programmaticHideAt = DateTime.UtcNow;
            }
            suppressBlurNotify = true;
            try { HiddenInput.IsEnabled = false; } catch { }
            suppressBlurNotify = false;
        }

        void TickPendingInputHide()
        {
            if (hideInputAt == DateTime.MinValue) return;
            if (DateTime.UtcNow < hideInputAt) return;
            hideInputAt = DateTime.MinValue;
            if (engineFieldFocused) return;
            Log.Write("input", "hide hidden input after blur debounce");
            DisableHiddenInput(true);
        }

        void HandleFieldFocus(ViewHost host, EngineEvent ev)
        {
            if (host == null || host.View == IntPtr.Zero) return;
            // A delayed blur from the opener must never blur a newly focused popup.
            if (ev.FieldKind == Osmosis.LW_FIELD_NONE && inputHost != host) return;
            if (ev.FieldKind != Osmosis.LW_FIELD_NONE && host != (popups.Count == 0 ? main : popups[popups.Count - 1])) return;
            fieldEpoch++;
            fieldBounds = new Windows.Foundation.Rect(ev.FieldX, ev.FieldY, Math.Max(0, ev.FieldW), Math.Max(0, ev.FieldH));
            if (inputHost != null && inputHost != host && engineFieldFocused && inputHost.View != IntPtr.Zero)
            {
                try { Osmosis.lw_text_blur(inputHost.View); } catch { }
            }
            inputHost = host;
            currentFieldKind = ev.FieldKind;
            currentEnterAction = ev.EnterAction;
            if (ev.FieldKind == Osmosis.LW_FIELD_NONE)
            {
                engineFieldFocused = false;
                hideInputAt = DateTime.UtcNow.AddMilliseconds(HideInputDelayMs);
                Log.Write("input", "field blur host=" + (host.IsPopup ? "popup" : "main") + " -> hide in " + HideInputDelayMs + "ms");
                return;
            }
            hideInputAt = DateTime.MinValue;
            engineFieldFocused = true;
            updatingInput = true;
            bool wasEnabled = HiddenInput.IsEnabled;
            try
            {
                HiddenInput.IsEnabled = true;
                HiddenInput.MaxLength = ev.MaxLength > 0 ? ev.MaxLength : 0;
                HiddenInput.InputScope = MakeInputScope(ev.FieldKind);
                string value = ev.FieldText ?? "";
                if (HiddenInput.Text != value) HiddenInput.Text = value;
                int len = HiddenInput.Text.Length;
                int s = Math.Max(0, Math.Min(ev.SelectionStart, len));
                int e = Math.Max(s, Math.Min(ev.SelectionEnd, len));
                HiddenInput.SelectionStart = s;
                HiddenInput.SelectionLength = e - s;
            }
            catch (Exception ex) { Log.Error("input", "field focus setup", ex); }
            finally { updatingInput = false; }
            uiText = HiddenInput.Text ?? "";
            suppressBlurNotify = true;
            bool focused = false;
            try { focused = HiddenInput.Focus(FocusState.Programmatic); } catch (Exception ex) { Log.Error("input", "HiddenInput.Focus", ex); }
            suppressBlurNotify = false;
            Log.Write("input", "field focus kind=" + ev.FieldKind + " rect=" + ev.FieldX + "," + ev.FieldY + "," + ev.FieldW + "x" + ev.FieldH +
                " enter=" + ev.EnterAction + " max=" + ev.MaxLength + " host=" + (host.IsPopup ? "popup" : "main") +
                " wasEnabled=" + wasEnabled + " focus=" + focused + " state=" + HiddenInput.FocusState);
            if (HiddenInput.FocusState == FocusState.Unfocused)
            {
                var ignored = RetryHiddenInputFocusAsync(host);
            }
            DateTime now = DateTime.UtcNow;
            if (host.Input != null && (now - host.Input.LastTouchAt).TotalMilliseconds < 700)
            {
                var keyboard = RestoreKeyboardAsync(fieldEpoch);
            }
            inputScrollUntil = now.AddMilliseconds(1200);
            nextInputScrollAt = now;
            // Move the hidden input onto the field so the OS keeps the keyboard anchored sensibly.
            try
            {
                double x = Math.Max(0, ev.FieldX);
                double y = Math.Max(0, ev.FieldY);
                HiddenInput.Margin = new Thickness(Math.Min(x, Math.Max(0, Root.ActualWidth - 8)), Math.Min(y, Math.Max(0, Root.ActualHeight - 8)), 0, 0);
            }
            catch { }
        }

        async Task RetryHiddenInputFocusAsync(ViewHost host)
        {
            try
            {
                await Task.Delay(80);
                if (!engineFieldFocused || inputHost != host) return;
                if (HiddenInput.FocusState != FocusState.Unfocused) return;
                if (!HiddenInput.IsEnabled) HiddenInput.IsEnabled = true;
                suppressBlurNotify = true;
                bool ok = false;
                try { ok = HiddenInput.Focus(FocusState.Programmatic); } catch (Exception ex) { Log.Error("input", "HiddenInput.Focus retry", ex); }
                suppressBlurNotify = false;
                Log.Write("input", "focus retry ok=" + ok + " state=" + HiddenInput.FocusState);
            }
            catch { }
        }

        void HandleFieldUpdate(ViewHost host, EngineEvent ev)
        {
            if (host != inputHost || !engineFieldFocused) return;
            if (ev.FieldW > 0 && ev.FieldH > 0)
                fieldBounds = new Windows.Foundation.Rect(ev.FieldX, ev.FieldY, ev.FieldW, ev.FieldH);
            if (ev.Sequence < inputSequence) return;
            updatingInput = true;
            try
            {
                HiddenInput.MaxLength = ev.MaxLength > 0 ? ev.MaxLength : 0;
                string value = ev.FieldText ?? "";
                if (HiddenInput.Text != value) HiddenInput.Text = value;
                int len = HiddenInput.Text.Length;
                int s = Math.Max(0, Math.Min(ev.SelectionStart, len));
                int e = Math.Max(s, Math.Min(ev.SelectionEnd, len));
                HiddenInput.SelectionStart = s;
                HiddenInput.SelectionLength = e - s;
            }
            catch { }
            finally { updatingInput = false; }
            uiText = HiddenInput.Text ?? "";
        }

        void TickInputScroll()
        {
            if (inputScrollUntil == DateTime.MinValue) return;
            DateTime now = DateTime.UtcNow;
            if (now >= inputScrollUntil)
            {
                inputScrollUntil = DateTime.MinValue;
                return;
            }
            if (now >= nextInputScrollAt && inputHost != null && inputHost.View != IntPtr.Zero)
            {
                nextInputScrollAt = now.AddMilliseconds(350);
                try { Osmosis.lw_view_run_script(inputHost.View, ScriptScroll, Scripts.ScrollActive); } catch { }
            }
        }

        void ApplyUiTextChange(string newText, string oldText)
        {
            if (inputHost == null || inputHost.View == IntPtr.Zero) return;
            IntPtr view = inputHost.View;
            int p = 0;
            while (p < oldText.Length && p < newText.Length && oldText[p] == newText[p]) p++;
            int s = 0;
            while (s < oldText.Length - p && s < newText.Length - p && oldText[oldText.Length - 1 - s] == newText[newText.Length - 1 - s]) s++;
            string inserted = newText.Substring(p, newText.Length - p - s);
            int selStart = HiddenInput.SelectionStart;
            int selLen = HiddenInput.SelectionLength;
            uint seq = ++inputSequence;
            uiText = newText;
            try { Osmosis.lw_text_edit(view, seq, p, oldText.Length - s, inserted, selStart, selStart + selLen); } catch { }
        }

        void SyncHiddenInputFromUi()
        {
            if (!engineFieldFocused || updatingInput || inputHost == null || inputHost.View == IntPtr.Zero) return;
            string newText = HiddenInput.Text ?? "";
            string oldText = uiText ?? "";
            if (newText == oldText) return;
            bool submitOnEnter = currentFieldKind != Osmosis.LW_FIELD_MULTILINE || currentEnterAction != 0;
            if (submitOnEnter && (newText.IndexOf('\n') >= 0 || newText.IndexOf('\r') >= 0))
            {
                string cleaned = newText.Replace("\r", "").Replace("\n", "");
                if (cleaned != oldText) ApplyUiTextChange(cleaned, oldText);
                updatingInput = true;
                try
                {
                    HiddenInput.Text = cleaned;
                    HiddenInput.SelectionStart = cleaned.Length;
                    HiddenInput.SelectionLength = 0;
                }
                catch { }
                finally { updatingInput = false; }
                uiText = cleaned;
                Log.Write("input", "enter from keyboard");
                try { Osmosis.lw_text_enter(inputHost.View); } catch { }
                return;
            }
            ApplyUiTextChange(newText, oldText);
        }

        void HiddenInputTextChanged(object sender, TextChangedEventArgs e)
        {
            SyncHiddenInputFromUi();
        }

        void HiddenInputKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || !engineFieldFocused || inputHost == null || inputHost.View == IntPtr.Zero) return;
            if (currentFieldKind != Osmosis.LW_FIELD_MULTILINE || currentEnterAction != 0)
            {
                e.Handled = true;
                Log.Write("input", "enter key");
                try { Osmosis.lw_text_enter(inputHost.View); } catch { }
            }
        }

        void HiddenInputLostFocus(object sender, RoutedEventArgs e)
        {
            double sinceHide = (DateTime.UtcNow - programmaticHideAt).TotalMilliseconds;
            if (updatingInput || suppressBlurNotify)
            {
                return;
            }
            if (sinceHide >= 0 && sinceHide < 800)
            {
                Log.Write("input", "hidden lostfocus ignored (programmatic hide " + ((int)sinceHide) + "ms ago)");
                return;
            }
            if (!engineFieldFocused) return;
            // Tapping the page (for example X's Continue button) makes the hidden
            // TextBox lose focus even though X's field is still focused and the
            // keyboard is still open. Blurring the engine field here cancelled the
            // user's tap, so instead keep the engine field and refocus the hidden
            // input after a short delay unless X itself blurred the field, the user
            // dismissed the keyboard, or we hid it programmatically.
            Log.Write("input", "hidden lostfocus while engine field focused -> schedule refocus");
            var ignored = RefocusHiddenInputAsync(fieldEpoch, 40);
        }

        async Task RefocusHiddenInputAsync(int epoch, int delayMs = 40)
        {
            try
            {
                await Task.Delay(delayMs);
                if (!engineFieldFocused || epoch != fieldEpoch) return;
                if (HiddenInput.FocusState != FocusState.Unfocused) return;
                if (!HiddenInput.IsEnabled) return;
                double sinceHide = (DateTime.UtcNow - programmaticHideAt).TotalMilliseconds;
                if (sinceHide >= 0 && sinceHide < ProgrammaticHideWindowMs && programmaticHides > 0) return;
                bool paneVisible = true;
                try { paneVisible = InputPane.GetForCurrentView().Visible; } catch { }
                if (!paneVisible) return;
                suppressBlurNotify = true;
                bool ok = false;
                try { ok = HiddenInput.Focus(FocusState.Programmatic); } catch (Exception ex) { Log.Error("input", "refocus", ex); }
                suppressBlurNotify = false;
                Log.Write("input", "refocus after lostfocus ok=" + ok + " state=" + HiddenInput.FocusState);
            }
            catch { }
        }

        void BlurInput()
        {
            fieldEpoch++;
            hideInputAt = DateTime.MinValue;
            if (inputHost != null && inputHost.View != IntPtr.Zero && engineFieldFocused)
            {
                engineFieldFocused = false;
                Log.Write("input", "BlurInput -> blur engine field");
                DisableHiddenInput(true);
                try { Osmosis.lw_text_blur(inputHost.View); } catch { }
            }
            else if (HiddenInput.IsEnabled && HiddenInput.FocusState != FocusState.Unfocused)
            {
                DisableHiddenInput(true);
            }
        }
    }
}
