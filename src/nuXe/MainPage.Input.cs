using System;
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
                };
                inputPane.Hiding += (s, a) =>
                {
                    if (engineFieldFocused && inputHost != null && inputHost.View != IntPtr.Zero)
                    {
                        engineFieldFocused = false;
                        suppressBlurNotify = true;
                        try { HiddenInput.IsEnabled = false; } catch { }
                        suppressBlurNotify = false;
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

        void HandleFieldFocus(ViewHost host, EngineEvent ev)
        {
            if (host == null || host.View == IntPtr.Zero) return;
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
                suppressBlurNotify = true;
                try { HiddenInput.IsEnabled = false; } catch { }
                suppressBlurNotify = false;
                return;
            }
            engineFieldFocused = true;
            updatingInput = true;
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
            catch { }
            finally { updatingInput = false; }
            uiText = HiddenInput.Text ?? "";
            suppressBlurNotify = true;
            try { HiddenInput.Focus(FocusState.Programmatic); } catch { }
            suppressBlurNotify = false;
            DateTime now = DateTime.UtcNow;
            inputScrollUntil = now.AddMilliseconds(1200);
            nextInputScrollAt = now;
            // Move the hidden input onto the field so the OS keeps the keyboard anchored sensibly.
            try
            {
                double scale = displayScale > 0.1f ? displayScale : 1f;
                double x = Math.Max(0, ev.FieldX) / scale;
                double y = Math.Max(0, ev.FieldY) / scale;
                HiddenInput.Margin = new Thickness(Math.Min(x, Math.Max(0, Root.ActualWidth - 8)), Math.Min(y, Math.Max(0, Root.ActualHeight - 8)), 0, 0);
            }
            catch { }
        }

        void HandleFieldUpdate(ViewHost host, EngineEvent ev)
        {
            if (host != inputHost || !engineFieldFocused) return;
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
                try { Osmosis.lw_text_enter(inputHost.View); } catch { }
            }
        }

        void HiddenInputLostFocus(object sender, RoutedEventArgs e)
        {
            if (updatingInput || suppressBlurNotify || !engineFieldFocused) return;
            engineFieldFocused = false;
            if (inputHost != null && inputHost.View != IntPtr.Zero)
            {
                try { Osmosis.lw_text_blur(inputHost.View); } catch { }
            }
        }

        void BlurInput()
        {
            if (inputHost != null && inputHost.View != IntPtr.Zero && engineFieldFocused)
            {
                engineFieldFocused = false;
                suppressBlurNotify = true;
                try { HiddenInput.IsEnabled = false; } catch { }
                suppressBlurNotify = false;
                try { Osmosis.lw_text_blur(inputHost.View); } catch { }
            }
        }
    }
}
