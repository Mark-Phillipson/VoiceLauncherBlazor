using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace RazorClassLibrary.Components
{
    public partial class DebounceInput : ComponentBase, IAsyncDisposable
    {
        [Inject] private IJSRuntime JSRuntime { get; set; } = default!;
        private CancellationTokenSource? _cts;
        private ElementReference _inputElement;
        private IJSObjectReference? _jsModule;
        private string CurrentValue { get; set; } = string.Empty;
        private string? _lastParentValue;
        private int _lastResetVersion;
        [Parameter] public int ResetVersion { get; set; }
        [Parameter] public string? Id { get; set; }
        [Parameter] public bool AutoFocus { get; set; } = false;
        [Parameter] public bool PreserveLocalValue { get; set; } = false;
        [Parameter] public bool ManualCommit { get; set; } = false;
        [Parameter] public string? Accesskey { get; set; }
        [Parameter] public string Autocomplete { get; set; } = "off";
        [Parameter] public string CssClass { get; set; } = "form-control selection-filter";
        [Parameter] public string Placeholder { get; set; } = string.Empty;
        [Parameter] public string AriaLabel { get; set; } = "Filter items";
        [Parameter] public string Value { get; set; } = string.Empty;
        [Parameter] public EventCallback<string> ValueChanged { get; set; }
        [Parameter] public EventCallback<string> OnInputChanged { get; set; }
        [Parameter] public EventCallback<string> OnDebounced { get; set; }
        [Parameter] public int DebounceMilliseconds { get; set; } = 300;
        [Parameter] public bool ImmediateOnEnter { get; set; } = true;
        [Parameter] public bool UpdateOnBlurOnly { get; set; } = false;

        protected override void OnParametersSet()
        {
            var incomingValue = Value ?? string.Empty;

            var valueChanged = !string.Equals(
                incomingValue,
                _lastParentValue,
                StringComparison.Ordinal);

            var resetRequested = ResetVersion != _lastResetVersion;

            if (resetRequested || (valueChanged && !PreserveLocalValue))
            {
                CurrentValue = incomingValue;
            }

            _lastParentValue = incomingValue;
            _lastResetVersion = ResetVersion;
        }

        private async Task OnInput(ChangeEventArgs e)
        {
            CurrentValue = e?.Value?.ToString() ?? string.Empty;
            var inputValue = CurrentValue;

            // Notify consumers immediately so they can invalidate pending actions
            // (such as auto-selection) while the debounce timer is still running.
            if (OnInputChanged.HasDelegate)
            {
                await OnInputChanged.InvokeAsync(inputValue);
            }

            if (ManualCommit || UpdateOnBlurOnly)
            {
                return;
            }

            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();

            var token = _cts.Token;

            try
            {
                await Task.Delay(DebounceMilliseconds, token);

                if (!token.IsCancellationRequested)
                {
                    await CommitValueAsync(inputValue);
                }
            }
            catch (TaskCanceledException) { }
        }

        private Task OnBlur(FocusEventArgs _)
        {
            if (ManualCommit || !UpdateOnBlurOnly)
            {
                return Task.CompletedTask;
            }

            return CommitValueAsync(CurrentValue);
        }

        private async Task OnKeyDown(KeyboardEventArgs e)
        {
            if (ImmediateOnEnter && e.Key == "Enter")
            {
                await CommitAsync();
            }
        }

        private async Task CommitValueAsync(string value)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;

            if (ValueChanged.HasDelegate)
            {
                await ValueChanged.InvokeAsync(value);
            }

            if (OnDebounced.HasDelegate)
            {
                await OnDebounced.InvokeAsync(value);
            }
        }

        public async Task FocusAsync() => await _inputElement.FocusAsync();

        public async Task CommitAsync()
        {
            // In manual mode, CurrentValue is intentionally not updated for every
            // browser input event. Read the DOM value once when the user commits.
            var value = CurrentValue;
            if (ManualCommit)
            {
                // Use the existing Razor Class Library ES module. It is already
                // imported by SelectionModal and does not depend on a window global.
                try
                {
                    _jsModule ??= await JSRuntime.InvokeAsync<IJSObjectReference>(
                        "import",
                        "./_content/RazorClassLibrary/selectionModalInterop.js");

                    value = await _jsModule.InvokeAsync<string>("getInputValue", _inputElement);
                }
                catch (JSDisconnectedException)
                {
                    return;
                }
                catch (JSException)
                {
                    return;
                }
            }

            CurrentValue = value ?? string.Empty;
            await CommitValueAsync(CurrentValue);
        }

        public async ValueTask DisposeAsync()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;

            if (_jsModule != null)
            {
                try
                {
                    await _jsModule.DisposeAsync();
                }
                catch (JSDisconnectedException) { }
                catch (JSException) { }
                _jsModule = null;
            }
        }
    }
}
