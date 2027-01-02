using Ardalis.GuardClauses;
using Blazored.Modal;
using Blazored.Modal.Services;
using Blazored.Toast.Services;
using DataAccessLibrary.DTO;
using DataAccessLibrary.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components.Web;

using System.Security.Claims;
using System.Linq;
using VoiceLauncher.Services;
using RazorClassLibrary.Services;
using RazorClassLibrary.Models;
using RazorClassLibrary.Components;

namespace RazorClassLibrary.Pages
{
   public partial class CustomIntelliSenseTable : ComponentBase, IDisposable
   {
      [Parameter]
      public bool IsActive { get; set; } = true;
      [Inject] public required ICustomIntelliSenseDataService CustomIntelliSenseDataService { get; set; }
      [Inject] public required NavigationManager NavigationManager { get; set; }
      [Inject] public ILogger<CustomIntelliSenseTable>? Logger { get; set; }
      [Inject] public required ILanguageDataService LanguageDataService { get; set; }
      [Inject] public required ICategoryDataService CategoryDataService { get; set; }
      [Inject] public required IToastService ToastService { get; set; }
      [CascadingParameter] public IModalService? Modal { get; set; }
      [Inject] public required ComponentCacheService Cache { get; set; }
      public string Title { get; set; } = "CustomIntelliSense Items (CustomIntelliSenses)";
      public string EditTitle { get; set; } = "Edit CustomIntelliSense Item (CustomIntelliSenses)";
      [Parameter] public string GlobalSearchTerm { get; set; } = "";
      [Parameter] public int CategoryId { get; set; }
      [Parameter] public int LanguageId { get; set; }
      [Parameter] public bool RunningInBlazorHybrid { get; set; } = false;
      [Parameter] public EventCallback CloseApplication { get; set; }
      [Parameter] public EventCallback MaximizeApplication { get; set; }
      [Parameter] public EventCallback<bool> CompactViewChanged { get; set; }

      private bool _compactView;
      private bool _isAddEditModalOpen;

      private async Task ToggleCompactView()
      {
         _compactView = !_compactView;
         await CompactViewChanged.InvokeAsync(_compactView);
      }

      private LanguageDTO? currentLanguage { get; set; }
      private CategoryDTO? currentCategory { get; set; }
      public List<CustomIntelliSenseDTO>? CustomIntelliSenseDTO { get; set; }
      public List<CustomIntelliSenseDTO>? FilteredCustomIntelliSenseDTO { get; set; }
      protected CustomIntelliSenseAddEdit? CustomIntelliSenseAddEdit { get; set; }
#pragma warning disable 414, 649
      private bool _loadFailed = false;
      private string? searchTerm = null;
#pragma warning restore 414, 649
      public string? SearchTerm
      {
         get => searchTerm;
         set => searchTerm = value;
      }
      public string? SearchInputText { get; set; }
      private Task OnSearchInputTextChanged(string value)
      {
         SearchInputText = value;
         return Task.CompletedTask;
      }
      // Lookup lists and selection state for header typeahead controls
      public List<LanguageDTO> Languages { get; set; } = new List<LanguageDTO>();
      public List<CategoryDTO> Categories { get; set; } = new List<CategoryDTO>();
      public int SelectedLanguageId { get; set; }
      public int SelectedCategoryId { get; set; }
      public string LanguageQuery { get; set; } = "";
      public string CategoryQuery { get; set; } = "";
      public List<LanguageDTO> LanguageSuggestions { get; set; } = new List<LanguageDTO>();
      public List<CategoryDTO> CategorySuggestions { get; set; } = new List<CategoryDTO>();
      public bool ShowLanguageSuggestions { get; set; } = false;
      public bool ShowCategorySuggestions { get; set; } = false;
      private int LanguageSuggestionIndex { get; set; } = -1;
      private int CategorySuggestionIndex { get; set; } = -1;
      private SelectionModal? _lookupSelectionModal;
      private string _lookupSelectionModalTitle = "Select";
      private string _activeLookupFilter = string.Empty;
      private List<SelectionItem> _lookupSelectionItems = new();

      private async Task LoadLookups()
      {
         try
         {
            // Load languages first so we can fetch categories for the selected language
            Languages = await LanguageDataService.GetAllLanguagesAsync();
            SelectedLanguageId = LanguageId;
            SelectedCategoryId = CategoryId;
            // Load categories filtered by the selected language when possible
            if (SelectedLanguageId > 0)
            {
               Categories = await CategoryDataService.GetAllCategoriesAsync("IntelliSense Command", SelectedLanguageId);
            }
            else
            {
               Categories = await CategoryDataService.GetAllCategoriesByTypeAsync("IntelliSense Command");
            }

            LanguageQuery = Languages.FirstOrDefault(l => l.Id == SelectedLanguageId)?.LanguageName ?? "";
            CategoryQuery = Categories.FirstOrDefault(c => c.Id == SelectedCategoryId)?.CategoryName ?? "";
         }
         catch (Exception ex)
         {
            Console.WriteLine(ex.Message);
         }
      }


      private async Task ShowLanguageFilterAsync()
      {
         _activeLookupFilter = "Language";
         _lookupSelectionModalTitle = "Select Language";
         _lookupSelectionItems = Languages
            .Where(item => !string.IsNullOrWhiteSpace(item.LanguageName))
            .Select(item => new SelectionItem { Id = item.Id.ToString(), Label = item.LanguageName })
            .OrderBy(item => item.Label)
            .ToList();

         if (_lookupSelectionModal != null)
            await _lookupSelectionModal.ShowAsync();
      }

      private async Task ShowCategoryFilterAsync()
      {
         _activeLookupFilter = "Category";
         _lookupSelectionModalTitle = "Select Category";
         _lookupSelectionItems = Categories
            .Where(item => !string.IsNullOrWhiteSpace(item.CategoryName))
            .Select(item => new SelectionItem { Id = item.Id.ToString(), Label = item.CategoryName })
            .OrderBy(item => item.Label)
            .ToList();

         if (_lookupSelectionModal != null)
            await _lookupSelectionModal.ShowAsync();
      }

      private async Task OnLookupFilterItemSelected(SelectionItem item)
      {
         if (!int.TryParse(item.Id, out var selectedId))
            return;

         if (_activeLookupFilter == "Language")
         {
            var language = Languages.FirstOrDefault(value => value.Id == selectedId);
            await SelectLanguageById(selectedId, language?.LanguageName ?? item.Label);
         }
         else if (_activeLookupFilter == "Category")
         {
            var category = Categories.FirstOrDefault(value => value.Id == selectedId);
            await SelectCategoryById(selectedId, category?.CategoryName ?? item.Label);
         }
      }

      public static string NormalizeSpeechInput(string? value)
      {
         if (string.IsNullOrWhiteSpace(value))
         {
            return string.Empty;
         }

         var cleaned = value.Trim();
         var collapsed = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", " ");
         var split = collapsed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

         if (split.Length <= 1)
         {
            return cleaned;
         }

         var normalizedParts = new List<string>();
         var currentLetters = new List<char>();

         foreach (var part in split)
         {
            if (part.Length == 1 && char.IsLetter(part[0]))
            {
               currentLetters.Add(part[0]);
               continue;
            }

            if (currentLetters.Count > 0)
            {
               normalizedParts.Add(new string(currentLetters.ToArray()));
               currentLetters.Clear();
            }

            normalizedParts.Add(part);
         }

         if (currentLetters.Count > 0)
         {
            normalizedParts.Add(new string(currentLetters.ToArray()));
         }

         return string.Join(" ", normalizedParts).Trim();
      }

      public static (int LanguageId, int CategoryId) ResolveSelectedIds(IEnumerable<LanguageDTO> languages, IEnumerable<CategoryDTO> categories, string? languageText, string? categoryText)
      {
         var normalizedLanguage = NormalizeSpeechInput(languageText);
         var normalizedCategory = NormalizeSpeechInput(categoryText);

         var languageId = 0;
         if (!string.IsNullOrWhiteSpace(normalizedLanguage))
         {
            var match = languages.FirstOrDefault(l =>
                !string.IsNullOrWhiteSpace(l.LanguageName) &&
                l.LanguageName.Contains(normalizedLanguage, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
               languageId = match.Id;
            }
         }

         var categoryId = 0;
         if (!string.IsNullOrWhiteSpace(normalizedCategory))
         {
            var match = categories.FirstOrDefault(c =>
                !string.IsNullOrWhiteSpace(c.CategoryName) &&
                c.CategoryName.Contains(normalizedCategory, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
               categoryId = match.Id;
            }
         }

         return (languageId, categoryId);
      }

      private async Task OnLanguageKeyDown(KeyboardEventArgs e)
      {
         if ((e.Key == "ArrowDown" || e.Code == "ArrowDown") && ShowLanguageSuggestions && LanguageSuggestions?.Count > 0)
         {
            LanguageSuggestionIndex = 0;
            await FocusLanguageSuggestion(LanguageSuggestionIndex);
         }
         else if (e.Key == "Enter")
         {
            // If a suggestion is highlighted, activate it.
            if (LanguageSuggestionIndex >= 0 && LanguageSuggestions != null && LanguageSuggestionIndex < LanguageSuggestions.Count)
            {
               var lang = LanguageSuggestions[LanguageSuggestionIndex];
               await SelectLanguageById(lang.Id, lang.LanguageName);
            }
            // If nothing is highlighted but suggestions exist, activate the first suggestion.
            else if (LanguageSuggestions != null && LanguageSuggestions.Count > 0)
            {
               var lang = LanguageSuggestions[0];
               await SelectLanguageById(lang.Id, lang.LanguageName);
            }
            // Fallback: if no suggestions but the input exactly matches a language, activate it.
            else
            {
               var exact = Languages.FirstOrDefault(l => string.Equals(l.LanguageName?.Trim(), LanguageQuery.Trim(), StringComparison.OrdinalIgnoreCase));
               if (exact != null)
               {
                  await SelectLanguageById(exact.Id, exact.LanguageName);
               }
            }
            // Prevent default browser behavior when possible (handled on client side if needed)
         }
         else if (e.Key == "Escape")
         {
            ShowLanguageSuggestions = false;
            LanguageSuggestionIndex = -1;
         }
      }

      private async Task OnCategoryInput(ChangeEventArgs e)
      {
         CategoryQuery = e?.Value?.ToString() ?? "";
         if (string.IsNullOrWhiteSpace(CategoryQuery))
         {
            CategorySuggestions.Clear();
            ShowCategorySuggestions = false;
         }
      }

      private async Task OnCategoryKeyDown(KeyboardEventArgs e)
      {
         if ((e.Key == "ArrowDown" || e.Code == "ArrowDown") && ShowCategorySuggestions && CategorySuggestions?.Count > 0)
         {
            CategorySuggestionIndex = 0;
            await FocusCategorySuggestion(CategorySuggestionIndex);
         }
         else if (e.Key == "Enter")
         {
            if (CategorySuggestionIndex >= 0 && CategorySuggestions != null && CategorySuggestionIndex < CategorySuggestions.Count)
            {
               var cat = CategorySuggestions[CategorySuggestionIndex];
               await SelectCategoryById(cat.Id, cat.CategoryName);
            }
            else if (CategorySuggestions != null && CategorySuggestions.Count > 0)
            {
               var cat = CategorySuggestions[0];
               await SelectCategoryById(cat.Id, cat.CategoryName);
            }
            else
            {
               var exact = Categories.FirstOrDefault(c => string.Equals(c.CategoryName?.Trim(), CategoryQuery.Trim(), StringComparison.OrdinalIgnoreCase));
               if (exact != null)
               {
                  await SelectCategoryById(exact.Id, exact.CategoryName);
               }
            }
         }
         else if (e.Key == "Escape")
         {
            ShowCategorySuggestions = false;
            CategorySuggestionIndex = -1;
         }
      }

      private async Task LoadCategoriesForLanguage(int languageId)
      {
         try
         {
            if (languageId <= 0)
            {
               Categories = await CategoryDataService.GetAllCategoriesByTypeAsync("IntelliSense Command");
            }
            else
            {
               Categories = await CategoryDataService.GetAllCategoriesAsync("IntelliSense Command", languageId);
            }
            // Update CategoryQuery to keep selected category visible if still applicable
            CategoryQuery = Categories.FirstOrDefault(c => c.Id == SelectedCategoryId)?.CategoryName ?? CategoryQuery;
         }
         catch (Exception ex)
         {
            Console.WriteLine(ex.Message);
         }
      }

      private async Task OnLanguageSuggestionKeyDown(KeyboardEventArgs e, int index)
      {
         // Guard against stale or out-of-range indices (suggestions can change between render and event)
         if (LanguageSuggestions == null || index < 0 || index >= LanguageSuggestions.Count)
         {
            ShowLanguageSuggestions = false;
            LanguageSuggestionIndex = -1;
            try { await JSRuntime.InvokeVoidAsyncSafe("setFocus", "LanguageInput"); } catch { }
            return;
         }
         if (e.Key == "ArrowDown")
         {
            var next = index + 1;
            if (next < LanguageSuggestions.Count)
            {
               LanguageSuggestionIndex = next;
               await FocusLanguageSuggestion(next);
            }
         }
         else if (e.Key == "ArrowUp")
         {
            var prev = index - 1;
            if (prev >= 0)
            {
               LanguageSuggestionIndex = prev;
               await FocusLanguageSuggestion(prev);
            }
            else
            {
               LanguageSuggestionIndex = -1;
               await JSRuntime.InvokeVoidAsyncSafe("setFocus", "LanguageInput");
            }
         }
         else if (e.Key == "Enter")
         {
            if (index >= 0 && index < LanguageSuggestions.Count)
            {
               var lang = LanguageSuggestions[index];
               await SelectLanguageById(lang.Id, lang.LanguageName);
            }
         }
         else if (e.Key == "Escape")
         {
            ShowLanguageSuggestions = false;
            LanguageSuggestionIndex = -1;
            await JSRuntime.InvokeVoidAsyncSafe("setFocus", "LanguageInput");
         }
      }

      private async Task OnCategorySuggestionKeyDown(KeyboardEventArgs e, int index)
      {
         // Guard against stale or out-of-range indices
         if (CategorySuggestions == null || index < 0 || index >= CategorySuggestions.Count)
         {
            ShowCategorySuggestions = false;
            CategorySuggestionIndex = -1;
            try { await JSRuntime.InvokeVoidAsyncSafe("setFocus", "CategoryInput"); } catch { }
            return;
         }
         if (e.Key == "ArrowDown")
         {
            var next = index + 1;
            if (next < CategorySuggestions.Count)
            {
               CategorySuggestionIndex = next;
               await FocusCategorySuggestion(next);
            }
         }
         else if (e.Key == "ArrowUp")
         {
            var prev = index - 1;
            if (prev >= 0)
            {
               CategorySuggestionIndex = prev;
               await FocusCategorySuggestion(prev);
            }
            else
            {
               CategorySuggestionIndex = -1;
               await JSRuntime.InvokeVoidAsyncSafe("setFocus", "CategoryInput");
            }
         }
         else if (e.Key == "Enter")
         {
            if (index >= 0 && index < CategorySuggestions.Count)
            {
               var cat = CategorySuggestions[index];
               await SelectCategoryById(cat.Id, cat.CategoryName);
            }
         }
         else if (e.Key == "Escape")
         {
            ShowCategorySuggestions = false;
            CategorySuggestionIndex = -1;
            await JSRuntime.InvokeVoidAsyncSafe("setFocus", "CategoryInput");
         }
      }

      private async Task FocusLanguageSuggestion(int index)
      {
         try
         {
            await JSRuntime.InvokeVoidAsyncSafe("setFocus", $"LanguageSuggestion_{index}");
         }
         catch { }
      }

      private async Task FocusCategorySuggestion(int index)
      {
         try
         {
            await JSRuntime.InvokeVoidAsyncSafe("setFocus", $"CategorySuggestion_{index}");
         }
         catch { }
      }

      // Handle Enter/Arrow/Escape when the suggestions list container has focus
      private async Task OnLanguageSuggestionsListKeyDown(KeyboardEventArgs e)
      {
         if (e.Key == "Enter")
         {
            if (LanguageSuggestionIndex >= 0 && LanguageSuggestions != null && LanguageSuggestionIndex < LanguageSuggestions.Count)
            {
               var lang = LanguageSuggestions[LanguageSuggestionIndex];
               await SelectLanguageById(lang.Id, lang.LanguageName);
            }
            else if (LanguageSuggestions != null && LanguageSuggestions.Count > 0)
            {
               var lang = LanguageSuggestions[0];
               await SelectLanguageById(lang.Id, lang.LanguageName);
            }
            return;
         }

         if (e.Key == "ArrowDown")
         {
            var next = Math.Min(LanguageSuggestionIndex + 1, (LanguageSuggestions?.Count ?? 1) - 1);
            if (next >= 0 && LanguageSuggestions != null && next < LanguageSuggestions.Count)
            {
               LanguageSuggestionIndex = next;
               await FocusLanguageSuggestion(next);
            }
         }
         else if (e.Key == "ArrowUp")
         {
            var prev = LanguageSuggestionIndex - 1;
            if (prev >= 0)
            {
               LanguageSuggestionIndex = prev;
               await FocusLanguageSuggestion(prev);
            }
            else
            {
               LanguageSuggestionIndex = -1;
               try { await JSRuntime.InvokeVoidAsyncSafe("setFocus", "LanguageInput"); } catch { }
            }
         }
         else if (e.Key == "Escape")
         {
            ShowLanguageSuggestions = false;
            LanguageSuggestionIndex = -1;
            try { await JSRuntime.InvokeVoidAsyncSafe("setFocus", "LanguageInput"); } catch { }
         }
      }

      private async Task OnCategorySuggestionsListKeyDown(KeyboardEventArgs e)
      {
         if (e.Key == "Enter")
         {
            if (CategorySuggestionIndex >= 0 && CategorySuggestions != null && CategorySuggestionIndex < CategorySuggestions.Count)
            {
               var cat = CategorySuggestions[CategorySuggestionIndex];
               await SelectCategoryById(cat.Id, cat.CategoryName);
            }
            else if (CategorySuggestions != null && CategorySuggestions.Count > 0)
            {
               var cat = CategorySuggestions[0];
               await SelectCategoryById(cat.Id, cat.CategoryName);
            }
            return;
         }

         if (e.Key == "ArrowDown")
         {
            var next = Math.Min(CategorySuggestionIndex + 1, (CategorySuggestions?.Count ?? 1) - 1);
            if (next >= 0 && CategorySuggestions != null && next < CategorySuggestions.Count)
            {
               CategorySuggestionIndex = next;
               await FocusCategorySuggestion(next);
            }
         }
         else if (e.Key == "ArrowUp")
         {
            var prev = CategorySuggestionIndex - 1;
            if (prev >= 0)
            {
               CategorySuggestionIndex = prev;
               await FocusCategorySuggestion(prev);
            }
            else
            {
               CategorySuggestionIndex = -1;
               try { await JSRuntime.InvokeVoidAsyncSafe("setFocus", "CategoryInput"); } catch { }
            }
         }
         else if (e.Key == "Escape")
         {
            ShowCategorySuggestions = false;
            CategorySuggestionIndex = -1;
            try { await JSRuntime.InvokeVoidAsyncSafe("setFocus", "CategoryInput"); } catch { }
         }
      }

      private async Task SelectLanguageById(int id, string? name = null)
      {
         SelectedLanguageId = id;
         LanguageQuery = name ?? Languages.FirstOrDefault(l => l.Id == id)?.LanguageName ?? "";
         ShowLanguageSuggestions = false;
         LanguageSuggestionIndex = -1;
         LanguageId = SelectedLanguageId;
         await InvalidateCache();
      }

      private async Task SelectCategoryById(int id, string? name = null)
      {
         SelectedCategoryId = id;
         CategoryQuery = name ?? Categories.FirstOrDefault(c => c.Id == id)?.CategoryName ?? "";
         ShowCategorySuggestions = false;
         CategorySuggestionIndex = -1;
         CategoryId = SelectedCategoryId;
         await InvalidateCache();
      }
      public string ExceptionMessage { get; set; } = string.Empty;
      public List<string>? PropertyInfo { get; set; }
      [CascadingParameter] public ClaimsPrincipal? User { get; set; }
      [Inject] public required IJSRuntime JSRuntime { get; set; }
      public bool ShowEdit { get; set; } = false;
      private bool ShowDeleteConfirm { get; set; }
      private int CustomIntelliSenseId { get; set; }
      private int pageNumber = 1;
      private int pageSize = 10;
      private int counter = 0;
      private int shortcutValue = 0;
      private bool _isLoading = false;
      private bool _disposed = false;
      private Task? _prefetchTask;
      private const int SEARCH_DEBOUNCE_MS = 300;
      protected override async Task OnInitializedAsync()
      {
         _compactView = RunningInBlazorHybrid;
         Console.WriteLine($"CustomIntelliSenseTable OnInitializedAsync - GlobalSearchTerm: '{GlobalSearchTerm}', LanguageId: {LanguageId}, CategoryId: {CategoryId}");
         // Load data first (it may set defaults), then load lookups so the autocomplete textboxes are prefilled
         await LoadData();
         await LoadLookups();
      }

      protected override async Task OnParametersSetAsync()
      {
         Console.WriteLine($"CustomIntelliSenseTable OnParametersSetAsync - GlobalSearchTerm: '{GlobalSearchTerm}', LanguageId: {LanguageId}, CategoryId: {CategoryId}");
         if (!string.IsNullOrWhiteSpace(GlobalSearchTerm))
         {
            Console.WriteLine($"Global search term detected, triggering LoadData");
            await LoadData();
         }
      }
      private string GetCacheKey(string suffix = "", int? pageNum = null) =>
          $"CustomIntelliSenseTable_{LanguageId}_{CategoryId}_{pageNum ?? pageNumber}_{pageSize}_{GlobalSearchTerm}{suffix}";

      private string GetFilterCacheKey() =>
          $"CustomIntelliSenseTable_Filter_{LanguageId}_{CategoryId}_{pageNumber}_{pageSize}_{GlobalSearchTerm}_{SearchTerm}";

      private async Task InvalidateCache()
      {
         Cache.InvalidateCache($"CustomIntelliSenseTable_{LanguageId}_{CategoryId}");
         await LoadData();
         // Refresh lookup lists and update the input query text to reflect current language/category
         await LoadLookups();
      }

      // Reset the filter and clear cache
      protected async Task ResetFilter()
      {
         // Clear all three filters, not just the free-text search.
         searchTerm = null;
         SearchInputText = string.Empty;
         LanguageQuery = string.Empty;
         CategoryQuery = string.Empty;
         SelectedLanguageId = 0;
         SelectedCategoryId = 0;
         LanguageId = 0;
         CategoryId = 0;
         pageNumber = 1;

         // Apply the empty filters directly so stale lookup selections cannot be restored.
         await ApplyWholeTableFilterAsync();

         // Refocus search input.
         try
         {
            if (JSRuntime != null)
            {
               await JSRuntime.InvokeVoidAsyncSafe("setFocus", "SearchInput");
            }
         }
         catch { }
      }

      private void PrefetchNextPage()
      {
         try
         {
            // Cancel any existing prefetch
            if (_prefetchTask != null && !_prefetchTask.IsCompleted)
            {
               return;
            }

            var nextPageKey = GetCacheKey("", pageNumber + 1);
            if (!string.IsNullOrWhiteSpace(GlobalSearchTerm))
            {
               return; // Don't prefetch during global search
            }

            _prefetchTask = Cache.GetOrSetAsync(nextPageKey, async () =>
            {
               var data = await CustomIntelliSenseDataService.GetAllCustomIntelliSensesAsync(
                  LanguageId, CategoryId, pageNumber + 1, pageSize);
               return new { Data = data, Language = currentLanguage, Category = currentCategory };
            });
         }
         catch
         {
            // Ignore prefetch errors
         }
      }

      protected override async Task OnAfterRenderAsync(bool firstRender)
      {
         if (firstRender && !_disposed)
         {
            try
            {
               if (JSRuntime != null)
               {
                  await JSRuntime.InvokeVoidAsyncSafe("setFocus", "SearchInput");
               }
            }
            catch (Exception exception)
            {
               Console.WriteLine(exception.Message);
            }
         }
      }
      private async Task AddNewCustomIntelliSense()
      {
         await MaximizeApplication.InvokeAsync();
         _isAddEditModalOpen = true;
         await SafeStateHasChangedAsync();

         try
         {
            var parameters = new ModalParameters();
            parameters.Add(nameof(CategoryId), CategoryId);
            parameters.Add(nameof(LanguageId), LanguageId);
            parameters.Add("RunningInBlazorHybrid", RunningInBlazorHybrid);
            var options = new ModalOptions()
            {
               Class = "blazored-modal-custom",
               Size = ModalSize.ExtraLarge
            };

            var formModal = Modal?.Show<CustomIntelliSenseAddEdit>("Add Custom Intelli Sense", parameters, options);
            if (formModal != null)
            {
               var result = await formModal.Result;
               if (!result.Cancelled)
               {
                  await InvalidateCache();
               }
            }
         }
         finally
         {
            _isAddEditModalOpen = false;
            await SafeStateHasChangedAsync();
            CustomIntelliSenseId = 0;
         }
      }
      private async Task ApplyFilterButton()
      {
         SearchTerm = NormalizeSpeechInput(SearchInputText);
         LanguageQuery = NormalizeSpeechInput(LanguageQuery);
         CategoryQuery = NormalizeSpeechInput(CategoryQuery);
         await ApplyWholeTableFilterAsync();
      }

      private async Task ApplyFilter()
      {
         await ApplyFilterButton();
      }

      private async Task ApplyWholeTableFilterAsync()
      {
         var normalizedSearch = NormalizeSpeechInput(SearchTerm);
         var normalizedLanguageFilter = NormalizeSpeechInput(LanguageQuery);
         var normalizedCategoryFilter = NormalizeSpeechInput(CategoryQuery);

         SelectedLanguageId = ResolveSelectedIds(Languages, Categories, normalizedLanguageFilter, string.Empty).LanguageId;
         SelectedCategoryId = ResolveSelectedIds(Languages, Categories, string.Empty, normalizedCategoryFilter).CategoryId;
         LanguageId = SelectedLanguageId;
         CategoryId = SelectedCategoryId;

         var filtered = await CustomIntelliSenseDataService.SearchCustomIntelliSensesAsync(
             normalizedSearch,
             string.IsNullOrWhiteSpace(normalizedLanguageFilter) ? null : normalizedLanguageFilter,
             string.IsNullOrWhiteSpace(normalizedCategoryFilter) ? null : normalizedCategoryFilter);

         CustomIntelliSenseDTO = filtered;
         FilteredCustomIntelliSenseDTO = filtered;
         SearchTerm = normalizedSearch;
         Title = $"({filtered.Count}) of {filtered.Count}";
         await SafeStateHasChangedAsync();
      }

      public static bool MatchesSearchTextFilter(CustomIntelliSenseDTO item, string? searchText)
      {
         if (item == null)
         {
            return false;
         }

         if (string.IsNullOrWhiteSpace(searchText))
         {
            return true;
         }

         var term = searchText.Trim();
         var normalizedValues = new[]
         {
            item.DisplayValue,
            item.SendKeysValue,
            item.CommandType,
            item.DeliveryType
         };

         return normalizedValues.Any(value =>
             !string.IsNullOrWhiteSpace(value) &&
             value.Contains(term, StringComparison.OrdinalIgnoreCase));
      }

      public static bool MatchesLanguageFilter(CustomIntelliSenseDTO item, string? languageText)
      {
         if (item == null)
         {
            return false;
         }

         if (string.IsNullOrWhiteSpace(languageText))
         {
            return true;
         }

         // The interface calls the legacy "Not Applicable" language "Snip".
         var effectiveLanguageText = string.Equals(languageText.Trim(), "Snip", StringComparison.OrdinalIgnoreCase)
            ? "Not Applicable"
            : languageText;
         var terms = SplitFilterTerms(effectiveLanguageText);
         if (terms.Count == 0)
         {
            return true;
         }

         return !string.IsNullOrWhiteSpace(item.LanguageName) &&
                terms.Any(term => item.LanguageName.Contains(term, StringComparison.OrdinalIgnoreCase));
      }

      public static bool MatchesCategoryFilter(CustomIntelliSenseDTO item, string? categoryText)
      {
         if (item == null)
         {
            return false;
         }

         if (string.IsNullOrWhiteSpace(categoryText))
         {
            return true;
         }

         var terms = SplitFilterTerms(categoryText);
         if (terms.Count == 0)
         {
            return true;
         }

         return !string.IsNullOrWhiteSpace(item.CategoryName) &&
                terms.Any(term => item.CategoryName.Contains(term, StringComparison.OrdinalIgnoreCase));
      }

      private static List<string> SplitFilterTerms(string? filterText)
      {
         if (string.IsNullOrWhiteSpace(filterText))
         {
            return new List<string>();
         }

         return filterText
             .Split(new[] { ',', ';', '|', '/', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
             .Select(t => NormalizeSpeechInput(t))
             .Where(t => !string.IsNullOrWhiteSpace(t))
             .Distinct(StringComparer.OrdinalIgnoreCase)
             .ToList();
      }

      private async Task ApplyLiveTextFilterAsync()
      {
         if (CustomIntelliSenseDTO == null)
         {
            return;
         }

         var filtered = CustomIntelliSenseDTO
             .Where(item => MatchesSearchTextFilter(item, SearchTerm))
             .Where(item => MatchesLanguageFilter(item, LanguageQuery))
             .Where(item => MatchesCategoryFilter(item, CategoryQuery))
             .ToList();

         FilteredCustomIntelliSenseDTO = filtered;
         await SafeStateHasChangedAsync();
      }
      protected void SortCustomIntelliSense(string sortColumn)
      {
         Guard.Against.Null(sortColumn, nameof(sortColumn));
         if (FilteredCustomIntelliSenseDTO == null)
         {
            return;
         }
         if (sortColumn == "DisplayValue")
         {
            FilteredCustomIntelliSenseDTO = FilteredCustomIntelliSenseDTO.OrderBy(v => v.DisplayValue).ToList();
         }
         else if (sortColumn == "DisplayValue Desc")
         {
            FilteredCustomIntelliSenseDTO = FilteredCustomIntelliSenseDTO.OrderByDescending(v => v.DisplayValue).ToList();
         }
         if (sortColumn == "SendKeysValue")
         {
            FilteredCustomIntelliSenseDTO = FilteredCustomIntelliSenseDTO.OrderBy(v => v.SendKeysValue).ToList();
         }
         else if (sortColumn == "SendKeysValue Desc")
         {
            FilteredCustomIntelliSenseDTO = FilteredCustomIntelliSenseDTO.OrderByDescending(v => v.SendKeysValue).ToList();
         }
         if (sortColumn == "CommandType")
         {
            FilteredCustomIntelliSenseDTO = FilteredCustomIntelliSenseDTO.OrderBy(v => v.CommandType).ToList();
         }
         else if (sortColumn == "CommandType Desc")
         {
            FilteredCustomIntelliSenseDTO = FilteredCustomIntelliSenseDTO.OrderByDescending(v => v.CommandType).ToList();
         }
         if (sortColumn == "DeliveryType")
         {
            FilteredCustomIntelliSenseDTO = FilteredCustomIntelliSenseDTO.OrderBy(v => v.DeliveryType).ToList();
         }
         else if (sortColumn == "DeliveryType Desc")
         {
            FilteredCustomIntelliSenseDTO = FilteredCustomIntelliSenseDTO.OrderByDescending(v => v.DeliveryType).ToList();
         }
      }
      private async Task DeleteCustomIntelliSense(int Id)
      {
         var parameters = new ModalParameters();
         if (CustomIntelliSenseDataService != null)
         {
            var customIntelliSense = await CustomIntelliSenseDataService.GetCustomIntelliSenseById(Id);
            parameters.Add("Title", "Please Confirm, Delete Custom Intelli Sense");
            parameters.Add("Message", $"DisplayValue: {customIntelliSense?.DisplayValue}");
            parameters.Add("ButtonColour", "danger");
            parameters.Add("Icon", "fa fa-trash");
            var formModal = Modal?.Show<RazorClassLibrary.Shared.BlazoredModalConfirmDialog>($"Delete Custom Intelli Sense ({customIntelliSense?.DisplayValue})?", parameters);
            if (formModal != null)
            {
               var result = await formModal.Result;
               if (!result.Cancelled)
               {
                  await CustomIntelliSenseDataService.DeleteCustomIntelliSense(Id);
                  ToastService?.ShowSuccess("Custom Intelli Sense deleted successfully");
                  await InvalidateCache();
               }
            }
         }
         CustomIntelliSenseId = Id;
      }

      private async Task EditCustomIntelliSense(int Id)
      {
         await MaximizeApplication.InvokeAsync();
         _isAddEditModalOpen = true;
         await SafeStateHasChangedAsync();

         try
         {
            var parameters = new ModalParameters();
            parameters.Add("Id", Id);
            parameters.Add("RunningInBlazorHybrid", RunningInBlazorHybrid);
            var options = new ModalOptions()
            {
               Class = "blazored-modal-custom",
               Size = ModalSize.ExtraLarge
            };
            var formModal = Modal?.Show<CustomIntelliSenseAddEdit>("Edit Custom Intelli Sense", parameters, options);
            if (formModal != null)
            {
               var result = await formModal.Result;
               if (!result.Cancelled)
               {
                  await InvalidateCache();
               }
            }
         }
         finally
         {
            _isAddEditModalOpen = false;
            await SafeStateHasChangedAsync();
            CustomIntelliSenseId = Id;
         }
      }
      private async Task CopyItemAsync(int customIntellisenseId)
      {
         var customIntelliSenseCurrent = FilteredCustomIntelliSenseDTO!.Where(i => i.Id == customIntellisenseId).FirstOrDefault();
         if (customIntelliSenseCurrent != null)
         {
            customIntelliSenseCurrent.SendKeysValue = FillInVariables(customIntelliSenseCurrent.SendKeysValue, customIntelliSenseCurrent);
         }
         if (JSRuntime != null && customIntelliSenseCurrent != null)
         {
            if (await JSRuntime.InvokeVoidAsyncSafe("clipboardCopy.copyText", customIntelliSenseCurrent.SendKeysValue))
            {
               var message = $"Copied Successfully: '{customIntelliSenseCurrent.SendKeysValue}'";
               ToastService!.ShowSuccess(message);
            }
            else
            {
               ToastService?.ShowError("Unable to copy the item to the clipboard.");
            }
         }
         if (RunningInBlazorHybrid)
         {
            await CloseApplication.InvokeAsync();
         }

      }
      private string FillInVariables(string itemToCopy, CustomIntelliSenseDTO CustomIntelliSenseDTO)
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
      private async Task CopyAndPasteAsync(int customIntellisenseId)
      {
         var customIntelliSenseCurrent = FilteredCustomIntelliSenseDTO!.Where(i => i.Id == customIntellisenseId).FirstOrDefault();
         if (customIntelliSenseCurrent != null)
         {
            customIntelliSenseCurrent.SendKeysValue = FillInVariables(customIntelliSenseCurrent.SendKeysValue, customIntelliSenseCurrent);
            CustomIntelliSenseDataService.SendSnippet(customIntelliSenseCurrent.SendKeysValue, customIntelliSenseCurrent);
         }
         await CopyItemAsync(customIntellisenseId);

         // if (JSRuntime != null && customIntelliSenseCurrent != null)
         // {
         //    try
         //    {
         //       // await JSRuntime.InvokeVoidAsyncSafe("clipboardCopy.copyText", itemToCopyAndPaste);
         //       await JSRuntime.InvokeVoidAsyncSafe("clipboardCopy.copyText", customIntelliSenseCurrent.SendKeysValue);
         //    }
         //    catch (System.Exception exception)
         //    {
         //       System.Console.WriteLine(exception.Message);
         //    }
         //    var message = $"Copied Successfully: '{customIntelliSenseCurrent.SendKeysValue}'";
         //    ToastService!.ShowSuccess(message);
         // }
         await Task.Delay(3000);
         if (RunningInBlazorHybrid)
         {
            await CloseApplication.InvokeAsync();
         }

      }

      // Helper method to highlight search terms
      private string HighlightSearchTerm(string text, string searchTerm)
      {
         if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(searchTerm))
            return text ?? "";

         var index = text.IndexOf(searchTerm, StringComparison.OrdinalIgnoreCase);
         if (index >= 0)
         {
            var before = text.Substring(0, index);
            var match = text.Substring(index, searchTerm.Length);
            var after = text.Substring(index + searchTerm.Length);
            return $"{before}<mark class='bg-warning'>{match}</mark>{after}";
         }
         return text;
      }
      private async Task LoadData()
      {
         Console.WriteLine($"=== LoadData called with GlobalSearchTerm: '{GlobalSearchTerm}' ===");
         try
         {
            _isLoading = true;
            await SafeStateHasChangedAsync();

            if (CustomIntelliSenseDataService != null)
            {
               if (LanguageId == 0) LanguageId = 8;
               if (CategoryId == 0) CategoryId = 34;

               // Try to get the complete state from cache
               var cacheKey = GetCacheKey();
               var filterCacheKey = GetFilterCacheKey();

               // Get the main data (language, category, and items)
               var cachedState = await Cache.GetOrSetAsync(cacheKey, async () =>
               {
                  // Load language and category data in parallel
                  var languageTask = LanguageDataService.GetLanguageById(LanguageId);
                  var categoryTask = CategoryDataService.GetCategoryById(CategoryId);                  // Load the data page
                  var dataTask = string.IsNullOrWhiteSpace(GlobalSearchTerm)
                      ? CustomIntelliSenseDataService.GetAllCustomIntelliSensesAsync(LanguageId, CategoryId, pageNumber, pageSize)
                      : CustomIntelliSenseDataService.SearchCustomIntelliSensesAsync(GlobalSearchTerm); // Global search without language/category restrictions

                  await Task.WhenAll(languageTask, categoryTask, dataTask);

                  return new
                  {
                     Language = await languageTask,
                     Category = await categoryTask,
                     Data = await dataTask
                  };
               });

               if (cachedState?.Data == null)
               {
                  // Invalidate cache if we got null data
                  await InvalidateCache();
                  throw new InvalidOperationException("Cache returned null data");
               }

               currentLanguage = cachedState.Language;
               currentCategory = cachedState.Category;
               // Ensure the autocomplete inputs reflect the currently loaded language/category
               if (currentLanguage != null)
               {
                  SelectedLanguageId = currentLanguage.Id;
                  LanguageQuery = currentLanguage.LanguageName ?? LanguageQuery;
               }
               if (currentCategory != null)
               {
                  SelectedCategoryId = currentCategory.Id;
                  CategoryQuery = currentCategory.CategoryName ?? CategoryQuery;
               }
               CustomIntelliSenseDTO = cachedState.Data;

               // Now apply filter and cache the filtered result
               var filteredResult = await Cache.GetOrSetAsync(filterCacheKey, () =>
               {
                  if (CustomIntelliSenseDTO == null)
                  {
                     return Task.FromResult(new List<CustomIntelliSenseDTO>());
                  }
                  if (string.IsNullOrEmpty(SearchTerm))
                  {
                     // No additional filtering needed since we're already paginated from the server
                     return Task.FromResult(CustomIntelliSenseDTO);
                  }
                  else
                  {
                     var temporary = SearchTerm.ToLower().Trim();
                     var filtered = CustomIntelliSenseDTO
                         .Where(v =>
                             v.DisplayValue != null && v.DisplayValue.ToLower().Contains(temporary) ||
                             v.SendKeysValue != null && v.SendKeysValue.ToLower().Contains(temporary) ||
                             v.CommandType != null && v.CommandType.ToLower().Contains(temporary) ||
                             v.DeliveryType != null && v.DeliveryType.ToLower().Contains(temporary)
                         )
                         .ToList();
                     return Task.FromResult(filtered);
                  }
               });

               if (filteredResult != null)
               {
                  FilteredCustomIntelliSenseDTO = filteredResult;
                  // Get total count from first item if available
                  var totalCount = CustomIntelliSenseDTO?.FirstOrDefault()?.TotalCount ?? 0;
                  Title = $"({FilteredCustomIntelliSenseDTO.Count}) of {totalCount}";

                  // Start prefetching next page
                  PrefetchNextPage();
               }
            }
         }
         catch (Exception e)
         {
            Logger?.LogError(e, "Exception occurred in LoadData Method, Getting Records from the Service");
            _loadFailed = true;
            ExceptionMessage = e.Message;
         }
         finally
         {
            _isLoading = false;
            await SafeStateHasChangedAsync();
         }
      }

      private async Task NextPageAsync()
      {
         // Cancel any prefetch task since we're actually moving to next page
         if (_prefetchTask != null && !_prefetchTask.IsCompleted)
         {
            // Wait for prefetch to complete since it might have our data
            try
            {
               await _prefetchTask;
            }
            catch
            {
               // Ignore prefetch errors
            }
         }

         pageNumber++;
         searchTerm = null; // Reset search when changing pages
         await LoadData();
         await SafeStateHasChangedAsync();
      }

      private async Task PreviousPageAsync()
      {
         pageNumber--;
         if (pageNumber < 1)
         {
            pageNumber = 1;
            return;
         }

         searchTerm = null; // Reset search when changing pages
         await LoadData();
         await SafeStateHasChangedAsync();
      }

      private Task SafeStateHasChangedAsync()
      {
         if (_disposed)
            return Task.CompletedTask;
         return InvokeAsync(StateHasChanged);
      }

      public void Dispose()
      {
         if (_disposed) return;
         _disposed = true;
      }
   }
}