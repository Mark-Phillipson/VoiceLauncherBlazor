using DataAccessLibrary.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RazorClassLibrary.Pages
{
    public partial class MultipleLaunchers : ComponentBase
    {
        [Inject] public required LauncherService LauncherService { get; set; }
        [Inject] public required NavigationManager NavigationManager { get; set; }
        [Inject] public required IJSRuntime JSRuntime { get; set; }

        public string? SearchTerm { get; set; }
        private List<DataAccessLibrary.Models.MultipleLauncher>? multipleLaunchers;
        private List<DataAccessLibrary.Models.Launcher>? launchers;
        private DataAccessLibrary.Models.MultipleLauncher multipleLauncher = new();
        public string? StatusMessage { get; set; }
        public string StatusClassName { get; set; } = "alert-info";
        private bool _loadFailed;

        protected override async Task OnInitializedAsync()
        {
            try
            {
                multipleLaunchers = await LauncherService.GetMultipleLaunchersAsync();
                launchers = await LauncherService.GetLaunchersAsync();
            }
            catch (Exception exception)
            {
                Console.WriteLine(exception);
                _loadFailed = true;
            }
        }

        private async Task DeleteBridge(DataAccessLibrary.Models.LauncherMultipleLauncherBridge bridge)
        {
            StatusMessage = await LauncherService.DeleteBridge(bridge);
            StatusClassName = "alert-success";
            multipleLaunchers = await LauncherService.GetMultipleLaunchersAsync(SearchTerm);
        }

        private void CreateBridge(int multipleLauncherId)
        {
            NavigationManager.NavigateTo($"/multiplelauncherbridge?multipleLauncherId={multipleLauncherId}");
        }

        private async Task SaveMultipleLauncher()
        {
            if (string.IsNullOrWhiteSpace(multipleLauncher.Description))
            {
                StatusMessage = "Enter a name for the launch group.";
                StatusClassName = "alert-warning";
                return;
            }

            StatusMessage = await LauncherService.SaveMultipleLauncher(multipleLauncher);
            StatusClassName = "alert-success";
            multipleLauncher = new DataAccessLibrary.Models.MultipleLauncher();
            multipleLaunchers = await LauncherService.GetMultipleLaunchersAsync(SearchTerm);
        }

        private async Task SaveMultipleLaunchers()
        {
            if (multipleLaunchers == null)
            {
                return;
            }

            multipleLaunchers = await LauncherService.SaveAllMultipleLauncher(multipleLaunchers);
            StatusMessage = "Launch group names saved.";
            StatusClassName = "alert-success";
        }

        private async Task DeleteMultipleLauncher(int multipleLauncherId)
        {
            StatusMessage = await LauncherService.DeleteMultipleLauncher(multipleLauncherId);
            StatusClassName = "alert-success";
            multipleLaunchers = await LauncherService.GetMultipleLaunchersAsync(SearchTerm);
        }

        private async Task LaunchAll(int multipleLauncherId)
        {
            var result = await LauncherService.LaunchMultipleByIdAsync(multipleLauncherId);
            StatusMessage = result.Summary;
            StatusClassName = result.Succeeded ? "alert-success" : "alert-danger";
        }

        private async Task ApplyFilter()
        {
            multipleLaunchers = await LauncherService.GetMultipleLaunchersAsync(SearchTerm);
        }

        private async Task CopyTalonCommand(string? description)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                StatusMessage = "Give this group a name before copying its Talon command.";
                StatusClassName = "alert-warning";
                return;
            }

            try
            {
                await JSRuntime.InvokeVoidAsync("navigator.clipboard.writeText", BuildTalonCommand(description));
                StatusMessage = $"Talon command for “{description}” copied to the clipboard.";
                StatusClassName = "alert-success";
            }
            catch (Exception exception)
            {
                StatusMessage = $"Could not copy the command: {exception.Message}";
                StatusClassName = "alert-warning";
            }
        }

        private static string GetTalonCommandPreview(string? description)
        {
            if (string.IsNullOrWhiteSpace(description))
            {
                return "Name this group to generate a command.";
            }

            var phrase = GetSpokenPhrase(description);
            return $"{phrase}: user.run_application_voice_admin_windows_forms_multi_launch({JsonSerializer.Serialize(description)} )";
        }

        private static string BuildTalonCommand(string description)
        {
            var phrase = GetSpokenPhrase(description);
            return $"{phrase}:\n    user.run_application_voice_admin_windows_forms_multi_launch({JsonSerializer.Serialize(description)})";
        }

        private static string GetSpokenPhrase(string? description)
        {
            var phrase = Regex.Replace(description ?? string.Empty, "[^a-zA-Z0-9 ]", " ");
            phrase = Regex.Replace(phrase, @"\s+", " ").Trim().ToLowerInvariant();
            return string.IsNullOrWhiteSpace(phrase) ? "start launch group" : $"start {phrase}";
        }

        private void ClearStatus()
        {
            StatusMessage = null;
        }
    }
}
