using Blazored.Modal;
using Blazored.Modal.Services;
using Blazored.Toast.Services;

using DataAccessLibrary.DTO;
using DataAccessLibrary.Services;

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

using RazorClassLibrary.helpers;
using RazorClassLibrary.Components;
using RazorClassLibrary.Models;

using VoiceLauncher.Services;

using WindowsInput;
using WindowsInput.Native;

namespace RazorClassLibrary.Pages
{
	public partial class CustomIntelliSenseAddEdit : ComponentBase
	{
		[Inject] public required IToastService ToastService { get; set; }
		[CascadingParameter] BlazoredModalInstance? ModalInstance { get; set; }
		[Inject] public required NavigationManager NavigationManager { get; set; }
		[Parameter] public string? Title { get; set; }
		[Parameter] public bool RunningInBlazorHybrid { get; set; } = false;
		[Inject] public ILogger<CustomIntelliSenseAddEdit>? Logger { get; set; }
		[Inject] public required IJSRuntime JSRuntime { get; set; }
		[Parameter] public int? Id { get; set; }
		[Parameter, SupplyParameterFromQuery(Name = "categoryId")] public int CategoryID { get; set; }
		[Parameter, SupplyParameterFromQuery(Name = "languageId")] public int LanguageId { get; set; }
		public CustomIntelliSenseDTO CustomIntelliSenseDTO { get; set; } = new CustomIntelliSenseDTO();//{ };
		[Inject] public required ICategoryDataService CategoryDataService { get; set; }

		private List<CategoryDTO> categories { get; set; } = new List<CategoryDTO>();
		[Inject] public required LanguageService LanguageService { get; set; }
		private List<DataAccessLibrary.Models.Language> languages { get; set; } = new List<DataAccessLibrary.Models.Language>();
		[Inject] public required ICustomIntelliSenseDataService CustomIntelliSenseDataService { get; set; }
		private string variable1 { get; set; } = "";
		private string variable2 { get; set; } = "";
		private string variable3 { get; set; } = "";
		private List<DataAccessLibrary.Models.GeneralLookup>? generalLookups { get; set; }
		private string example { get; set; } = "";
		[Inject] public required GeneralLookupService GeneralLookupDataService { get; set; }
		bool _saveOnly = false;
#pragma warning disable 414, 649
		bool TaskRunning = false;
#pragma warning restore 414, 649
		string Message = "";
		private SelectionModal? _selectionModal;
		private string SelectionModalTitle { get; set; } = "Select";
		private List<SelectionItem> SelectionModalItems { get; set; } = new();

		private string GetSelectedLanguageLabel()
		{
			var selected = languages.FirstOrDefault(item => item.Id == CustomIntelliSenseDTO.LanguageId);
			if (selected == null) return "Select Language or Main Category";
			return string.Equals(selected.LanguageName, "Not Applicable", StringComparison.OrdinalIgnoreCase) ? "Snip" : selected.LanguageName;
		}

		private string GetSelectedCategoryLabel()
		{
			return categories.FirstOrDefault(item => item.Id == CustomIntelliSenseDTO.CategoryId)?.CategoryName ?? "Select Category or Subcategory";
		}

		private async Task ShowLanguageSelectorAsync()
		{
			SelectionModalTitle = "Select Language or Main Category";
			SelectionModalItems = languages
				.Select(item => new SelectionItem
				{
					Id = item.Id.ToString(),
					Label = string.Equals(item.LanguageName, "Not Applicable", StringComparison.OrdinalIgnoreCase) ? "Snip" : item.LanguageName
				})
				.OrderBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
				.ToList();
			await InvokeAsync(StateHasChanged);
			if (_selectionModal != null) await _selectionModal.ShowAsync();
		}

		private async Task ShowCategorySelectorAsync()
		{
			SelectionModalTitle = "Select Category or Subcategory";
			SelectionModalItems = categories
				.Select(item => new SelectionItem { Id = item.Id.ToString(), Label = item.CategoryName })
				.OrderBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
				.ToList();
			await InvokeAsync(StateHasChanged);
			if (_selectionModal != null) await _selectionModal.ShowAsync();
		}

		private Task OnSelectorItemSelected(SelectionItem item)
		{
			if (!int.TryParse(item.Id, out var selectedId)) return Task.CompletedTask;
			if (SelectionModalTitle.StartsWith("Select Language", StringComparison.Ordinal))
				CustomIntelliSenseDTO.LanguageId = selectedId;
			else
				CustomIntelliSenseDTO.CategoryId = selectedId;
			return InvokeAsync(StateHasChanged);
		}

		protected override async Task OnInitializedAsync()
		{
			if (CustomIntelliSenseDataService == null)
			{
				return;
			}
			if (Id > 0)
			{
				var result = await CustomIntelliSenseDataService.GetCustomIntelliSenseById((int)Id);
				if (result != null)
				{
					CustomIntelliSenseDTO = result;
				}
			}
			else
			{

				if (CategoryID > 0)
				{
					CustomIntelliSenseDTO.CategoryId = CategoryID;
				}
				if (LanguageId > 0)
				{
					CustomIntelliSenseDTO.LanguageId = LanguageId;
				}
				CustomIntelliSenseDTO.DeliveryType = "Copy and Paste";
				CustomIntelliSenseDTO.CommandType = "SendKeys";
			}
			categories = await CategoryDataService.GetAllCategoriesByTypeAsync("IntelliSense Command");
			languages = await LanguageService.GetLanguagesAsync();
			generalLookups = await GeneralLookupDataService.GetGeneralLookUpsAsync("Delivery Type");
		}

		protected override async Task OnAfterRenderAsync(bool firstRender)
		{
			if (firstRender)
			{
				try
				{
					if (JSRuntime != null)
					{
						// When language and category were carried forward for a similar snippet,
// put the cursor straight into the first field the user needs to enter.
var focusTarget = CategoryID > 0 && LanguageId > 0
    ? "DisplayValue"
    : "LanguageId";
await JSRuntime.InvokeVoidAsyncSafe("setFocus", focusTarget);
					}
				}
				catch (Exception exception)
				{
					Console.WriteLine(exception.Message);
				}
			}
		}
		public async Task CloseAsync()
		{
			if (ModalInstance != null)
				await ModalInstance.CancelAsync();
		}
		protected async Task HandleValidSubmit()
		{
			if (TaskRunning)
			{
				return;
			}

			TaskRunning = true;
			try
			{
				if ((Id == 0 || Id == null) && CustomIntelliSenseDataService != null)
				{
					CustomIntelliSenseDTO? result = await CustomIntelliSenseDataService.AddCustomIntelliSense(CustomIntelliSenseDTO);
					if (result == null)
					{
						Logger?.LogError("Custom Intelli Sense failed to add, please investigate Error Adding New Custom Intelli Sense");
						ToastService?.ShowError("Custom Intelli Sense failed to add, please investigate Error Adding New Custom Intelli Sense");
						return;
					}

					CustomIntelliSenseDTO = result;
					Id = result.Id;
					ToastService?.ShowSuccess("Custom Intelli Sense added successfully");
				}
				else if (CustomIntelliSenseDataService != null)
				{
					var updatedRecord = await CustomIntelliSenseDataService.UpdateCustomIntelliSense(CustomIntelliSenseDTO, "");
					if (updatedRecord == null)
					{
						Logger?.LogError("Custom Intelli Sense failed to update, please investigate Error Updating Custom Intelli Sense {Id}", CustomIntelliSenseDTO.Id);
						ToastService?.ShowError("Custom Intelli Sense failed to update, please investigate Error Updating Custom Intelli Sense");
						return;
					}

					CustomIntelliSenseDTO = updatedRecord;
					Id = updatedRecord.Id;
					ToastService?.ShowSuccess("The Custom Intelli Sense updated successfully");
				}

				if (ModalInstance != null && !_saveOnly)
				{
					await ModalInstance.CloseAsync(ModalResult.Ok(true));
				}
				_saveOnly = false;
			}
			finally
			{
				TaskRunning = false;
			}
		}
		private async Task CopyItemAsync(string itemToCopy)
		{
			if (string.IsNullOrEmpty(itemToCopy)) { return; }
			itemToCopy = FillInVariables(itemToCopy);
			if (JSRuntime != null)
			{
				if (await JSRuntime.InvokeVoidAsyncSafe("clipboardCopy.copyText", itemToCopy))
				{
					var message = $"Copied Successfully: '{itemToCopy}'";
					ToastService!.ShowSuccess(message + " Copy Item");
				}
				else
				{
					ToastService?.ShowError("Unable to copy the item to the clipboard.");
				}
			}

		}

		private string FillInVariables(string itemToCopy)
		{
			if (itemToCopy.Contains("`Variable1`") && !string.IsNullOrWhiteSpace(CustomIntelliSenseDTO.Variable1))
			{
				itemToCopy = itemToCopy.Replace("`Variable1`", CustomIntelliSenseDTO.Variable1);
			}
			if (itemToCopy.Contains("`Variable2`") && !string.IsNullOrWhiteSpace(CustomIntelliSenseDTO.Variable2))
			{
				itemToCopy = itemToCopy.Replace("`Variable2`", CustomIntelliSenseDTO.Variable2);
			}
			if (itemToCopy.Contains("`Variable3`") && !string.IsNullOrWhiteSpace(CustomIntelliSenseDTO.Variable3))
			{
				itemToCopy = itemToCopy.Replace("`Variable3`", CustomIntelliSenseDTO.Variable3);
			}

			return itemToCopy;
		}

		private void CopyAndPasteAsync(string itemToCopyAndPaste)
		{
			itemToCopyAndPaste = FillInVariables(itemToCopyAndPaste);
			CustomIntelliSenseDataService.SendSnippet(itemToCopyAndPaste, CustomIntelliSenseDTO);
		}



		private async Task CallChangeAsync(string elementId)
		{
			if (JSRuntime == null)
			{
				return;
			}
			await JSRuntime.InvokeVoidAsyncSafe("CallChange", elementId);
			example = FillInVariables(CustomIntelliSenseDTO.SendKeysValue);
		}
		private async Task DeleteRecord()
		{
			if (Id > 0)
			{
				await CustomIntelliSenseDataService!.DeleteCustomIntelliSense((int)Id);
				NavigationManager.NavigateTo("/intellisenses");
			}
		}
		private void CreateSnippet()
		{
			var result = ManageSnippets.CreateSnippet(CustomIntelliSenseDTO);
			Message = result;
		}
		private async Task CreateVisualStudioCodeSnippetAsync()
		{
			var result = ManageSnippets.CreateVisualStudioCodeSnippet(CustomIntelliSenseDTO);
			await CopyItemAsync(result);
			Message = result;
		}
		private void ResetMessage()
		{
			Message = string.Empty;
		}
		private void ToggleSaveOnly()
		{
			_saveOnly = !_saveOnly;
		}
		private void CreateAnotherSimilarSnippet()
		{
			var languageId = CustomIntelliSenseDTO.LanguageId;
			var categoryId = CustomIntelliSenseDTO.CategoryId;

			// Start a genuinely new record while carrying forward only the two selections
			// that are shared by the batch. The saved record is left untouched.
			CustomIntelliSenseDTO = new CustomIntelliSenseDTO
			{
				LanguageId = languageId,
				CategoryId = categoryId,
				DeliveryType = "Copy and Paste",
				CommandType = "SendKeys"
			};
			Id = null;
			Message = string.Empty;
			example = string.Empty;
			variable1 = string.Empty;
			variable2 = string.Empty;
			variable3 = string.Empty;
			_saveOnly = false;

			NavigationManager.NavigateTo(
				$"/customintellisense?languageId={languageId}&categoryId={categoryId}",
				forceLoad: true);
		}

		private void GoToCustomIntellisenseTable()
		{
			NavigationManager.NavigateTo("/intellisenses", true);
		}
	}
}