using Ardalis.GuardClauses;
using WindowsInput;
using WindowsInput.Native;

using Blazored.Modal;
using Blazored.Modal.Services;
using Blazored.Toast.Services;

using DataAccessLibrary.DTO;
using DataAccessLibrary.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using RazorClassLibrary.helpers;
using RazorClassLibrary.Shared;
using RazorClassLibrary.Components;
using RazorClassLibrary.Models;

using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;

namespace RazorClassLibrary.Pages
{
	public partial class LauncherTable : ComponentBase, IDisposable
	{
		[Parameter]
		public bool IsActive { get; set; }=true;
		[Inject] public ILauncherDataService? LauncherDataService { get; set; }
		[Inject] public ICategoryDataService? CategoryDataService { get; set; }
		[Inject] public LauncherMultipleLauncherBridgeDataService? LauncherMultipleLauncherBridgeDataService { get; set; }
		[Inject] public NavigationManager? NavigationManager { get; set; }
		[Inject] public ILogger<LauncherTable>? Logger { get; set; }
		[Inject] public IToastService? ToastService { get; set; }
		[CascadingParameter] public IModalService? Modal { get; set; }
		public string Title { get; set; } = "Launcher Items (Launchers)";
		private List<CategoryDTO> _categories = new List<CategoryDTO>();
		[Parameter] public int CategoryId { get; set; } = 0;
		[Parameter] public EventCallback CloseApplication { get; set; }
		[Parameter] public bool RunningInBlazorHybrid { get; set; }
        
		[Parameter] public string GlobalSearchTerm { get; set; } = "";
		public required AlphabetHelper Alphabet { get; set; } = new AlphabetHelper();
		private int alphabetCounter = 0;
		private string? currentLetter = "";

		public List<LauncherDTO>? LauncherDTO { get; set; }
		public List<LauncherDTO>? FilteredLauncherDTO { get; set; }
		protected LauncherAddEdit? LauncherAddEdit { get; set; }
#pragma warning disable 414, 649
		private bool _loadFailed = false;
		private string? searchTerm = null;
		private string? _randomColor1;
		string Message = "";
        private bool _disposed = false;
#pragma warning restore 414, 649
		private ElementReference searchInputLabel;
		private int SearchResetVersion;
		private SelectionModal? _selectionModal;
		private List<SelectionItem> _categorySelectionItems = new();

		private string SelectedCategoryLabel =>
			CategoryId == 0
				? "Choose Category"
				: _categories.FirstOrDefault(category => category.Id == CategoryId)?.CategoryName ?? "Choose Category";

		private async Task ShowCategoryFilterAsync()
		{
			_categorySelectionItems = new List<SelectionItem>
			{
				new SelectionItem { Id = "0", Label = "All Categories" }
			};
			_categorySelectionItems.AddRange(_categories
				.OrderBy(category => category.CategoryName)
				.Select(category => new SelectionItem
				{
					Id = category.Id.ToString(),
					Label = category.CategoryName
				}));
			if (_selectionModal != null)
				await _selectionModal.ShowAsync();
		}

		private async Task OnCategoryFilterItemSelected(SelectionItem item)
		{
			if (int.TryParse(item.Id, out var categoryId))
				await OnCategorySelectedAsync(categoryId);
		}
		public string? SearchTerm {
			get => searchTerm;
			set {
				searchTerm = value;
				_ = LoadData(); // Always reload from backend when search changes
			}
		}

        
		[Parameter] public string? ServerSearchTerm { get; set; }
		public string ExceptionMessage { get; set; } = string.Empty;
		public List<string>? PropertyInfo { get; set; }
		[CascadingParameter] public ClaimsPrincipal? User { get; set; }
		[Inject] public IJSRuntime? JSRuntime { get; set; }

		protected override async Task OnInitializedAsync()
		{
			Alphabet.BuildAlphabet();
			await LoadData();
		}
		[Parameter] public bool RefreshData { get; set; }

		protected override async Task OnParametersSetAsync()
		{
			// If CategoryId is supplied (not zero), always force reload from DB (bypass cache)
			if (CategoryId != 0)
			{
				await LoadData(true);
			}
			else
			{
				await LoadData(RefreshData);
			}
		}
		private async Task LoadData(bool forceRefresh = false)
		{
			// Always load categories fresh
			if (CategoryDataService != null)
			{
				try
				{
					_categories = await CategoryDataService.GetAllCategoriesAsync("Launch Applications", 0);
				}
				catch (Exception ex)
				{
					Logger?.LogError(ex, "Failed to load categories.");
				}
			}

			// If no filters, show no results
			bool hasFilter = CategoryId != 0 || !string.IsNullOrWhiteSpace(GlobalSearchTerm) || !string.IsNullOrWhiteSpace(SearchTerm);

			if (!hasFilter)
			{
				LauncherDTO = new List<LauncherDTO>();
				FilteredLauncherDTO = new List<LauncherDTO>();
				Title = "Apply Filter";
				await SafeStateHasChangedAsync();
				return;
			}

			CategoryDTO? category = null;
			try
			{
				List<LauncherDTO> result = new List<LauncherDTO>();
				if (LauncherDataService != null)
				{
					// If a local SearchTerm is present and a category is selected, load that
					// category's launchers and apply the filter locally so searches stay
					// scoped to the current category. If no category is selected, fall
					// back to the server-side search which searches across all categories.
					if (!string.IsNullOrWhiteSpace(SearchTerm))
					{
						if (CategoryId != 0)
						{
							result = await LauncherDataService.GetAllLaunchersAsync(CategoryId);
						}
						else
						{
							result = await LauncherDataService.SearchLaunchersAsync(SearchTerm);
						}
					}
					else if (!string.IsNullOrWhiteSpace(GlobalSearchTerm))
					{
						// GlobalSearchTerm is intended to search across everything
						result = await LauncherDataService.SearchLaunchersAsync(GlobalSearchTerm);
					}
					else
					{
						result = await LauncherDataService.GetAllLaunchersAsync(CategoryId);
					}
					LauncherDTO = result.ToList();
				}
			}
			catch (Exception e)
			{
				Logger?.LogError(e, "Exception occurred in LoadData Method, Getting Records from the Service");
				_loadFailed = true;
				ExceptionMessage = e.Message;
				LauncherDTO = new List<LauncherDTO>();
			}

				LauncherDTO ??= new List<LauncherDTO>();
				FilteredLauncherDTO = new List<LauncherDTO>(LauncherDTO);
				// If we loaded category results for a local SearchTerm, apply the
				// local filter here so the search is scoped to the selected category.
				if (!string.IsNullOrWhiteSpace(SearchTerm) && CategoryId != 0)
				{
					ApplyFilter();
					FilteredLauncherDTO = FilteredLauncherDTO
						.OrderBy(l => l.SortOrder)
						.ThenBy(l => l.Name)
						.ToList();
				}
				else
				{
					// Backend already returned the correctly filtered list (global search or full category list)
					FilteredLauncherDTO = FilteredLauncherDTO
						.OrderBy(l => l.SortOrder)
						.ThenBy(l => l.Name)
						.ToList();
				}

			if (CategoryDataService != null && CategoryId != 0)
			{
				category = await CategoryDataService.GetCategoryById(CategoryId);
			}

			if (!string.IsNullOrWhiteSpace(GlobalSearchTerm))
			{
				Title = $"Launchers matching '{GlobalSearchTerm}' ({FilteredLauncherDTO.Count})";
				if (!string.IsNullOrWhiteSpace(SearchTerm) && FilteredLauncherDTO.Count != LauncherDTO.Count)
				{
					Title += $" and '{SearchTerm}'";
				}
			}
			else if (category != null)
			{
				Title = $"Launcher Category: {category.CategoryName} ({FilteredLauncherDTO.Count})";
				if (!string.IsNullOrWhiteSpace(SearchTerm)) Title += $" (filtered by '{SearchTerm}')";
			}
			else
			{
				Title = $"Filtered Launchers ({FilteredLauncherDTO.Count})";
			}
			await SafeStateHasChangedAsync();
		}
			protected override async Task OnAfterRenderAsync(bool firstRender)
			{
				if (firstRender && !_disposed)
				{
					try
					{
						if (JSRuntime != null)
						{
							await JSRuntime.InvokeVoidAsync("setFocus", "SearchInput");
						}
					}
					catch (Exception exception)
					{
						Console.WriteLine(exception.Message);
					}
				}
			}
		void AddNewLauncherAsync()
		{
			if (NavigationManager != null)
			{
				NavigationManager.NavigateTo("/launcheradd");
			}
		}

		private void ApplyFilter()
		{
			if (FilteredLauncherDTO == null || LauncherDTO == null)
			{
				return;
			}
			if (string.IsNullOrEmpty(SearchTerm))
			{
				FilteredLauncherDTO = LauncherDTO
					.OrderBy(v => v.SortOrder)
					.ThenBy(v => v.Name)
					.ToList();
				Title = $"All Launcher ({FilteredLauncherDTO.Count})";
			}
			else
			{
				var temporary = SearchTerm.ToLower().Trim();
				FilteredLauncherDTO = LauncherDTO
					 .Where(v =>
					 v.Name != null && v.Name.ToLower().Contains(temporary)
					  || v.CommandLine != null && v.CommandLine.ToLower().Contains(temporary)
					 )
					 .ToList();
				Title = $"Filtered Launchers ({FilteredLauncherDTO.Count})";
				if (FilteredLauncherDTO.Count == 1 && RunningInBlazorHybrid)
				{
					// Fire and Forget
					_ = ProcessLaunching(FilteredLauncherDTO.First().Id);
				}
			}
		}
		protected void SortLauncher(string sortColumn)
		{
			Guard.Against.Null(sortColumn, nameof(sortColumn));
			if (FilteredLauncherDTO == null)
			{
				return;
			}
			if (sortColumn == "Name")
			{
				FilteredLauncherDTO = FilteredLauncherDTO.OrderBy(v => v.Name).ToList();
			}
			else if (sortColumn == "Name Desc")
			{
				FilteredLauncherDTO = FilteredLauncherDTO.OrderByDescending(v => v.Name).ToList();
			}
			if (sortColumn == "CommandLine")
			{
				FilteredLauncherDTO = FilteredLauncherDTO.OrderBy(v => v.CommandLine).ToList();
			}
			else if (sortColumn == "CommandLine Desc")
			{
				FilteredLauncherDTO = FilteredLauncherDTO.OrderByDescending(v => v.CommandLine).ToList();
			}
		}
		async Task DeleteLauncherAsync(int Id)
		{
			//Optionally remove child records here or warn about their existence
			//var ? = await ?DataService.GetAllLauncher(Id);
			//if (? != null)
			//{
			//	ToastService.ShowWarning($"It is not possible to delete a launcher that is linked to one or more companies! You would have to delete the companys first. {?.Count()}");
			//	return;
			//}
			var parameters = new ModalParameters();
			if (LauncherDataService != null)
			{
				Message = "";
				var launcher = await LauncherDataService.GetLauncherById(Id);
				parameters.Add("Title", "Please Confirm, Delete Launcher");
				parameters.Add("Message", $"Name: {launcher?.Name}");
				parameters.Add("ButtonColour", "danger");
				parameters.Add("Icon", "fa fa-trash");
				if (LauncherMultipleLauncherBridgeDataService != null)
				{
					var multiple = await LauncherMultipleLauncherBridgeDataService.GetLMLBsAsync(launcher?.Id, null);
					if (multiple != null && multiple.Count > 0)
					{
						parameters.Add("Message", $"Name: {launcher?.Name} is linked to {multiple.Count} Multiple Launchers. Please delete the links first.");
						parameters.Add("ButtonColour", "warning");
						parameters.Add("Icon", "fa fa-exclamation-triangle");
					}
				}
				var formModal = Modal?.Show<BlazoredModalConfirmDialog>($"Delete  Launcher ({launcher?.Name})?", parameters);
				if (formModal != null)
				{
					var result = await formModal.Result;
					if (!result.Cancelled)
					{
						try
						{
							await LauncherDataService.DeleteLauncher(Id);
						}
						catch (Exception exception)
						{
							Message = exception.Message;
							ToastService?.ShowError($"Error deleting Launcher: {Message}");
							await LoadData();
							return;
						}
						ToastService?.ShowSuccess(" Launcher deleted successfully");
						await LoadData();
						if (searchTerm != null)
						{
							ApplyFilter();
						}
					}
				}
			}
		}
		void EditLauncherAsync(int Id)
		{
			if (NavigationManager != null)
			{
				NavigationManager.NavigateTo($"/launcheredit/{Id}");
			}
		}
		private async Task ProcessLaunching(int id)
		{
			var launcher = LauncherDTO?.FirstOrDefault(l => l.Id == id);
			if (launcher == null) { return; }
			static string RemoveSurroundingQuotes(string? value)
			{
				var trimmed = value?.Trim() ?? string.Empty;
				if (trimmed.Length >= 2 &&
					((trimmed.StartsWith("\"") && trimmed.EndsWith("\"")) ||
					 (trimmed.StartsWith("'") && trimmed.EndsWith("'"))))
				{
					return trimmed.Substring(1, trimmed.Length - 2).Trim();
				}
				return trimmed;
			}

			var cmd = RemoveSurroundingQuotes(launcher.CommandLine);
			var workingDirectory = RemoveSurroundingQuotes(launcher.WorkingDirectory);
			var arguments = launcher.Arguments?.Trim() ?? string.Empty;
			// Remove file:// or file:/// prefix if present
			if (cmd.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
			{
				// For file:///C:/path style, remove the scheme
				var idx = cmd.IndexOf(':', 5);
				if (idx >= 0)
				{
					cmd = cmd.Substring(5);
				}
				else
				{
					cmd = cmd.Substring(5);
				}
			}
			var lower = cmd.ToLowerInvariant();
			// If it's an HTTP link, navigate to it
			if (lower.StartsWith("http") && NavigationManager != null)
			{
				NavigationManager.NavigateTo(launcher.CommandLine ?? string.Empty, true, false);
			}
			// If it's a markdown file, navigate to the MarkdownViewer page with the file path as a query parameter
			else if ((lower.EndsWith(".md") || lower.EndsWith(".markdown")) && NavigationManager != null)
			{
				// URL encode the file path and navigate to the viewer
				var encoded = Uri.EscapeDataString(cmd);
				NavigationManager.NavigateTo($"/markdownviewer?file={encoded}");
			}
			else
			{
				try
				{
					// Capture PowerShell errors so a failed Start-Process is visible to the user.
					var quotePowerShell = (string value) => "'" + value.Replace("'", "''") + "'";
					var script = "$ErrorActionPreference = 'Stop'; try { ";
					script += $"$started = Start-Process -FilePath {quotePowerShell(cmd)}";
					if (!string.IsNullOrWhiteSpace(workingDirectory))
					{
						script += $" -WorkingDirectory {quotePowerShell(workingDirectory)}";
					}
					if (!string.IsNullOrWhiteSpace(arguments))
					{
						script += $" -ArgumentList {quotePowerShell(arguments)}";
					}
					script += " -WindowStyle Maximized -PassThru -ErrorAction Stop; ";
					script += "if ($null -eq $started) { throw 'Start-Process did not return a process.' }; ";
					script += "[Console]::Out.WriteLine('STARTED_PID=' + $started.Id); ";
					script += "} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";

					var encodedScript = Convert.ToBase64String(
						System.Text.Encoding.Unicode.GetBytes(script));
					var powerShellPath = System.IO.Path.Combine(
						Environment.GetFolderPath(Environment.SpecialFolder.System),
						@"WindowsPowerShell\v1.0\powershell.exe");

					var psi = new ProcessStartInfo
					{
						FileName = powerShellPath,
						Arguments = $"-NoProfile -NonInteractive -EncodedCommand {encodedScript}",
						UseShellExecute = false,
						CreateNoWindow = true,
						RedirectStandardOutput = true,
						RedirectStandardError = true
					};

					using var process = Process.Start(psi)
						?? throw new InvalidOperationException("Windows did not start PowerShell.");
					var standardOutputTask = process.StandardOutput.ReadToEndAsync();
					var standardErrorTask = process.StandardError.ReadToEndAsync();
					await process.WaitForExitAsync();
					var standardOutput = await standardOutputTask;
					var standardError = await standardErrorTask;

					if (process.ExitCode != 0)
					{
						var detail = string.IsNullOrWhiteSpace(standardError)
							? $"PowerShell exited with code {process.ExitCode}. {standardOutput}".Trim()
							: standardError.Trim();
						Logger?.LogError("PowerShell launcher failed. CommandLine={CommandLine}; WorkingDirectory={WorkingDirectory}; Error={Error}",
							cmd, launcher.WorkingDirectory, detail);
						ToastService?.ShowError($"Failed to launch {launcher.Name}: {detail}");
						Message = detail;
						return;
					}

					Logger?.LogInformation("Launcher started. Name={Name}; CommandLine={CommandLine}; WorkingDirectory={WorkingDirectory}; Result={Result}",
						launcher.Name, cmd, launcher.WorkingDirectory, standardOutput.Trim());
				}
				catch (Exception exception)
				{
					Message = exception.Message;
					Logger?.LogError(exception, "Failed to start launcher process. CommandLine={CommandLine}; WorkingDirectory={WorkingDirectory}; Arguments={Arguments}",
						cmd, launcher.WorkingDirectory, launcher.Arguments);
					ToastService?.ShowError($"Failed to launch {launcher.Name}: {exception.Message}");
					return;
				}
				await CloseApplication.InvokeAsync();
			}
		}

		public string RandomColour { get { _randomColor1 = GetColour(); return _randomColor1; } set => _randomColor1 = value; }
		public string GetColour()
		{
			var random = new Random();
			return string.Format("#{0:X6}", random.Next(0x1000000)); // = "#A197B9"

		}
		private async Task OnCategorySelectedAsync(int value)
		{
			CategoryId = value;
			await LoadData(true); // Ensure data is reloaded and filtered by the new CategoryId

			// The category modal has closed; move focus to the next useful control.
			try
			{
				if (!_disposed && JSRuntime != null)
				{
					await JSRuntime.InvokeVoidAsync("setFocus", "SearchInput");
				}
			}
			catch (Exception exception)
			{
				Logger?.LogDebug(exception, "Could not move focus to the launcher name filter.");
			}
		}
		private async Task SaveDataToJsonFile(List<LauncherDTO> data)
		{
			// Cache logic removed
		}
		private async Task<List<LauncherDTO>?> LoadDataFromJsonFile()
		{
			// Cache logic removed
			return null;
		}
        protected async Task ResetFilter()
        {
			SearchTerm=string.Empty;
			SearchResetVersion++; // Increment the reset version to trigger DebounceInput reset
            // Clear the local search term and message
            searchTerm = null;
            Message = string.Empty;

            // Reload data from service and cache using forceRefresh
            await LoadData(true);

            // Apply default filter (no search term)
            ApplyFilter();

            // Set focus back to search input
			try
			{
				if (!_disposed && JSRuntime != null)
				{
					await JSRuntime.InvokeVoidAsync("setFocus", "SearchInput");
				}
			}
			catch { }
        }

		private Task SafeStateHasChangedAsync()
		{
			if (_disposed) return Task.CompletedTask;
			return InvokeAsync(StateHasChanged);
		}

		public void Dispose()
		{
			_disposed = true;
		}
	}
}
