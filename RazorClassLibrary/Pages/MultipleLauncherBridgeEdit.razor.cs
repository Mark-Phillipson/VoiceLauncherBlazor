using DataAccessLibrary.Models;
using DataAccessLibrary.Services;

using Microsoft.AspNetCore.Components;

namespace RazorClassLibrary.Pages
{
    public partial class MultipleLauncherBridgeEdit : ComponentBase
    {
        [Inject]
        public LauncherMultipleLauncherBridgeDataService? LauncherMultipleLauncherBridgeService { get; set; }
        [Inject]
        public LauncherService? LauncherService { get; set; }
        [Inject]
        public NavigationManager? NavigationManager { get; set; }

        public LauncherMultipleLauncherBridge LauncherMultipleLauncherBridge { get; set; } = new LauncherMultipleLauncherBridge();
        public List<DataAccessLibrary.Models.Launcher>? Launchers { get; set; } = new List<DataAccessLibrary.Models.Launcher>();
        public List<MultipleLauncher> MultipleLaunchers { get; set; } = new List<MultipleLauncher>();

        [Parameter]
        public int MultipleLauncherBridgeId { get; set; }

        // Set by the "Create Link" button on the Multiple Launchers page so the right group is pre-selected.
        [SupplyParameterFromQuery(Name = "multipleLauncherId")]
        public int? PreselectedMultipleLauncherId { get; set; }

        public string? Message { get; set; }
        public bool ShowDialog { get; set; } = false;
        protected override async Task OnInitializedAsync()
        {
            if (LauncherService != null)
            {
                Launchers = (await LauncherService.GetLaunchersAsync(maximumRows: 5000)).ToList();
                MultipleLaunchers = await LauncherService.GetMultipleLaunchersAsync();
            }
            if (MultipleLauncherBridgeId != 0 && LauncherMultipleLauncherBridgeService != null)
            {
                var bridge = await LauncherMultipleLauncherBridgeService.GetLauncherMultipleLauncherBridgeAsync(MultipleLauncherBridgeId);
                if (bridge != null)
                {
                    LauncherMultipleLauncherBridge = bridge;
                }
            }
            else
            {
                LauncherMultipleLauncherBridge = new LauncherMultipleLauncherBridge() { };
            }

            // The <select> elements display their first option, but the bound model value stays 0 until the
            // user changes the selection. Initialise the model to what is actually displayed so saving works.
            if (LauncherMultipleLauncherBridge.LauncherId <= 0 && Launchers != null && Launchers.Count > 0)
            {
                LauncherMultipleLauncherBridge.LauncherId = Launchers[0].Id;
            }
            if (LauncherMultipleLauncherBridge.MultipleLauncherId <= 0 && MultipleLaunchers.Count > 0)
            {
                var preselected = PreselectedMultipleLauncherId;
                LauncherMultipleLauncherBridge.MultipleLauncherId =
                    preselected.HasValue && MultipleLaunchers.Any(m => m.Id == preselected.Value)
                        ? preselected.Value
                        : MultipleLaunchers[0].Id;
            }
        }

        protected async Task HandleValidSubmit()
        {
            Message = null;
            if (LauncherService == null)
            {
                return;
            }

            if (LauncherMultipleLauncherBridge.LauncherId <= 0 || LauncherMultipleLauncherBridge.MultipleLauncherId <= 0)
            {
                Message = "Please choose both a launcher and a Multiple Launcher (create a Multiple Launcher first if the list is empty).";
                return;
            }

            try
            {
                // Save a plain copy holding only the ids, not the loaded Launcher/MultipleLauncher object graph.
                // LauncherService.SaveBridge also clears the cached list so the new link shows straight away.
                var toSave = new LauncherMultipleLauncherBridge
                {
                    Id = LauncherMultipleLauncherBridge.Id,
                    LauncherId = LauncherMultipleLauncherBridge.LauncherId,
                    MultipleLauncherId = LauncherMultipleLauncherBridge.MultipleLauncherId
                };
                await LauncherService.SaveBridge(toSave);
                NavigationManager?.NavigateTo("/multiplelaunchers");
            }
            catch (Exception exception)
            {
                Message = "The link could not be saved: " + (exception.InnerException?.Message ?? exception.Message);
            }
        }

        protected void NavigateToOverview()
        {
            NavigationManager?.NavigateTo("/multiplelaunchers");
        }
        protected async Task DeleteLauncherMultipleLauncherBridge()
        {
            try
            {
                if (LauncherService != null)
                {
                    await LauncherService.DeleteBridge(LauncherMultipleLauncherBridge);
                }
            }
            catch (Exception exception)
            {
                Message = "The link could not be deleted: " + (exception.InnerException?.Message ?? exception.Message);
                ShowDialog = false;
                return;
            }
            ShowDialog = false;
            NavigationManager?.NavigateTo("/multiplelaunchers");
        }
        protected void ShowDeleteConfirmation()
        {
            ShowDialog = true;
        }
        protected void CancelDelete()
        {
            ShowDialog = false;
        }

    }
}
