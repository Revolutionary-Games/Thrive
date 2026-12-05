using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;

/// <summary>
///   Central store of game information for the player. Acts like a browser. Can be opened in-game and from the main
///   menu. Some pages relating to a game in progress are only available in-game.
/// </summary>
public partial class Thriveopedia : ControlWithInput, ISpeciesDataProvider
{
    /// <summary>
    ///   All Thriveopedia pages and their associated items in the page tree.
    /// </summary>
    private readonly Dictionary<IThriveopediaPage, TreeItem> allPages = new();

    /// <summary>
    ///   Page history for backwards navigation.
    /// </summary>
    private readonly Stack<IThriveopediaPage> pageHistory = new();

    /// <summary>
    ///   Page future for forwards navigation (if the player has already gone backwards).
    /// </summary>
    private readonly Stack<IThriveopediaPage> pageFuture = new();

    /// <summary>
    ///   A lock to avoid <see cref="DoBackgroundPageSearch(string)"/> and a <see cref="Invoke"/> task from
    ///   using the arrays at the same time
    /// </summary>
    private readonly object backgroundThreadArrayLock = new();

#pragma warning disable CA2213
    [Export]
    private TextureButton backButton = null!;

    [Export]
    private TextureButton forwardButton = null!;

    [Export]
    private MarginContainer pageContainer = null!;

    [Export]
    private PanelContainer pageTreeContainer = null!;

    [Export]
    private AnimationPlayer pageTreeContainerAnim = null!;

    [Export]
    private Label pageTitle = null!;

    [Export]
    private Button viewOnlineButton = null!;

    [Export]
    private Tree pageTree = null!;

    /// <summary>
    ///   The home page for the Thriveopedia. Keep a special reference so we can return to it easily.
    /// </summary>
    [Export]
    private ThriveopediaHomePage homePage = null!;

    /// <summary>
    ///   The stage dropdown is stored here, so it can be used as a parent for the stage-specific items when they are
    ///   added to the page tree.
    /// </summary>
    private TreeItem stageDropdown = null!;

    private PackedScene speciesPageScene = null!;
    private PackedScene extinctPageScene = null!;
#pragma warning restore CA2213

    private bool treeCollapsed;

    /// <summary>
    ///   Details for the game currently in progress. Null if opened from the main menu.
    /// </summary>
    private GameProperties? currentGame;

    /// <summary>
    ///   The currently open Thriveopedia page.
    /// </summary>
    private IThriveopediaPage? selectedPage;

    /// <summary>
    ///   Flag indicating whether the Thriveopedia has created all wiki pages, since we need to generate them if not.
    /// </summary>
    private bool hasGeneratedWiki;

    /// <summary>
    ///   As Thriveopedias are now persistent, we need to know once the game-properties parent-page is created
    /// </summary>
    private bool currentGamePagesAdded;

    /// <summary>
    ///   Have all the pages searchable string been cached before a search?
    /// </summary>
    private bool presearchCache;

    /// <summary>
    ///   The currently selected stage to view
    /// </summary>
    private Stage currentSelectedStage;

    /// <summary>
    ///   Has the input field changed while it still running a background search?
    ///   Then after the search is completed a new one whit the <see cref="currentSearchText"/> will start
    /// </summary>
    private bool requestingNewSearch;

    /// <summary>
    ///   Is currently running a background search.
    /// </summary>
    private bool runningBackgroundSearch;

    /// <summary>
    ///   Tracks the amount of time since the last update on the search
    /// </summary>
    private double searchTimer;

    /// <summary>
    ///   The text to search in the next background search.
    /// </summary>
    private string currentSearchText = string.Empty;

    /// <summary>
    ///   Has the Search bar updated after the start of a new Search?
    /// </summary>
    private bool isSearchDirty;

    /// <summary>
    ///   Reusable string distance array for <see cref="DoBackgroundPageSearch(string)"/>.
    ///   This array will increase when needed
    /// </summary>
    private int[] searchDistanceArray = Array.Empty<int>();

    /// <summary>
    ///   Reusable visibility array for <see cref="DoBackgroundPageSearch(string)"/>.
    ///   This array will increase when needed
    /// </summary>
    private bool[] visibilityArray = Array.Empty<bool>();

    [Signal]
    public delegate void OnThriveopediaClosedEventHandler();

    [Signal]
    public delegate void OnSceneChangedEventHandler();

    /// <summary>
    ///   The currently open Thriveopedia page. Defaults to the home page if none has been set.
    /// </summary>
    public IThriveopediaPage SelectedPage
    {
        get => selectedPage ?? homePage;
        set
        {
            // Hide the last page and show the new page
            if (selectedPage != null)
            {
                selectedPage.Hide();

                if (selectedPage is ITransientPage transient && !transient.Pinned)
                {
                    // If navigating away from a non-pinned transient page, destroy the page
                    GD.Print("Removing transient page due to navigation away from it: ", selectedPage.PageName);

                    var pageToDelete = selectedPage;
                    selectedPage = null;
                    RemovePage(pageToDelete);
                }
            }

            selectedPage = value;
            selectedPage.Show();

            UpdateNavigationWithSelectedPage();
        }
    }

    /// <summary>
    ///   Details for the game currently in progress. Null if opened from the main menu. When set, initialises all
    ///   pages requiring an active game.
    /// </summary>
    public GameProperties? CurrentGame
    {
        get => currentGame;
        set
        {
            // We only want to initialise these pages once per game
            if (value == currentGame)
                return;

            currentGame = value;

            // When changing the current game, we want to delete pages related to the old world
            // Need to delete items in right order to delete the children first
            RemoveTransientPages(true);
            RemovePageIfExists("WorldSpecies");

            // Add all pages associated with a game in progress
            if (currentGame != null)
            {
                if (!currentGamePagesAdded)
                {
                    AddPage("CurrentWorld");
                    AddPage("PatchMap");
                    AddPage("EvolutionaryTree");
                    currentGamePagesAdded = true;
                }

                // This is always added to be the last page
                AddPage("WorldSpecies");

                // Load world-pinned pages
                foreach (var pinnedPage in currentGame.ThriveopediaData.PinnedPages)
                {
                    try
                    {
                        GetPage(pinnedPage);
                    }
                    catch (Exception e)
                    {
                        GD.PrintErr($"Failed to load pinned page: {pinnedPage}, error: {e.Message}");
                    }
                }
            }

            // Notify all pages of the new game properties
            foreach (var page in allPages.Keys)
                page.CurrentGame = currentGame;
        }
    }

    public override void _Ready()
    {
        speciesPageScene = GD.Load<PackedScene>("res://src/thriveopedia/pages/ThriveopediaSpeciesInfoPage.tscn");
        extinctPageScene = GD.Load<PackedScene>("res://src/thriveopedia/pages/ThriveopediaExtinctSpeciesPage.tscn");

        // Create and hide a blank root to avoid home being used as the root
        pageTree.CreateItem();
        pageTree.HideRoot = true;

        allPages.Add(homePage, CreateTreeItem(homePage, null));

        // Add all pages not associated with a game in progress
        AddPage("Museum");

        pageHistory.Push(homePage);
        SelectedPage = homePage;
    }

    public override void _EnterTree()
    {
        base._EnterTree();

        ThriveopediaManager.ReportActiveThriveopedia(this);
        Localization.Instance.OnTranslationsChanged += OnTranslationsChanged;
    }

    public override void _ExitTree()
    {
        base._ExitTree();

        ThriveopediaManager.RemoveActiveThriveopedia(this);
        Localization.Instance.OnTranslationsChanged -= OnTranslationsChanged;
    }

    public override void _Process(double delta)
    {
        searchTimer += delta;
        if (isSearchDirty && searchTimer > 0.1)
        {
            BeginBackgroundSearch();
        }
    }

    public override void _Notification(int what)
    {
        base._Notification(what);

        if (what == NotificationVisibilityChanged && Visible)
        {
            if (!hasGeneratedWiki)
            {
                AddPage("WikiRoot");
                AddStageDropdown();

                foreach (var page in ThriveopediaWikiPage.GenerateAllWikiPages())
                    AddPage(page.Name, page);

                hasGeneratedWiki = true;
            }

            foreach (var page in allPages.Keys)
                page.OnThriveopediaOpened();
        }
    }

    /// <summary>
    ///   Opens the Thriveopedia from the main menu.
    /// </summary>
    public void OpenFromMainMenu()
    {
        // Shouldn't do anything if already open
        if (Visible)
            return;

        Show();
    }

    /// <summary>
    ///   Opens the Thriveopedia from a particular game.
    /// </summary>
    public void OpenInGame(GameProperties game)
    {
        // Shouldn't do anything if already open
        if (Visible)
            return;

        CurrentGame = game;

        Show();
    }

    [RunOnKeyDown("ui_cancel", Priority = Constants.SUBMENU_CANCEL_PRIORITY, RunWhilePaused = true)]
    public bool OnEscapePressed()
    {
        // Only handle keypress when visible
        if (!Visible)
            return false;

        Exit();

        // If opened in a game, hide the pause menu too
        return currentGame == null;
    }

    /// <summary>
    ///   Opens an existing Thriveopedia page and adds it to the page history.
    /// </summary>
    /// <param name="pageName">The name of the page</param>
    /// <param name="playSound">Plays a button press sound if true</param>
    public void ChangePage(string pageName, bool playSound = true)
    {
        // By default, assume we're navigating to this page normally
        ChangePage(pageName, true, true, playSound);
    }

    public Species? GetActiveSpeciesData(uint speciesId, bool printErrors = true)
    {
        if (CurrentGame == null)
        {
            if (printErrors)
                PrintErrorAboutCurrentGame();
            return null;
        }

        CurrentGame.GameWorld.TryGetSpecies(speciesId, out var species);
        return species;
    }

    /// <summary>
    ///   Gets an existing page by name.
    /// </summary>
    /// <param name="name">The name of the desired page</param>
    /// <returns>The Thriveopedia page with the given name</returns>
    /// <exception cref="KeyNotFoundException">If no page with the given name exists</exception>
    public IThriveopediaPage GetPage(string name)
    {
        foreach (var page in allPages)
        {
            if (page.Key.PageName == name)
                return page.Key;
        }

        if (name.StartsWith("species:"))
        {
            var specialName = name.Split("species:", 2)[1];
            if (uint.TryParse(specialName, out var speciesId))
            {
                var species = GetActiveSpeciesData(speciesId);

                if (species == null)
                {
                    GD.Print($"No species data exists for {speciesId} so showing extinct page");

                    var extinctPage = extinctPageScene.Instantiate<ThriveopediaExtinctSpeciesPage>();
                    extinctPage.SpeciesId = speciesId;
                    AddPage(extinctPage.PageName, extinctPage);
                    return extinctPage;
                }

                var instance = speciesPageScene.Instantiate<ThriveopediaSpeciesInfoPage>();
                instance.SpeciesToShow = species;

                AddPage(instance.PageName, instance);
                return instance;
            }
        }

#if DEBUG
        GD.PrintErr($"Couldn't find page with name: {name}, existing pages:");
        foreach (var page in allPages)
        {
            GD.Print(page.Key.PageName);
        }

        if (Debugger.IsAttached)
            Debugger.Break();
#endif

        throw new KeyNotFoundException($"No page with name {name} found");
    }

    /// <summary>
    ///   Updates navigation elements in the Thriveopedia UI to reflect a newly selected page.
    /// </summary>
    private void UpdateNavigationWithSelectedPage()
    {
        // The home page is always the first in the history, so ignore it
        backButton.Disabled = pageHistory.Count <= 1;
        forwardButton.Disabled = pageFuture.Count == 0;

        pageTitle.Text = SelectedPage.TranslatedPageName;
        SelectInTreeWithoutEvent(SelectedPage);

        viewOnlineButton.Visible = SelectedPage is ThriveopediaWikiPage;
    }

    /// <summary>
    ///   Adds a page to the Thriveopedia
    /// </summary>
    /// <param name="name">The name of the page</param>
    /// <param name="page">
    ///   Pre-configured page if the scene filename does not match the page name or the page needs extra adjustment
    /// </param>
    private void AddPage(string name, IThriveopediaPage? page = null)
    {
        if (allPages.Keys.Any(p => p.PageName == name))
            throw new InvalidOperationException($"Attempted to add duplicate page with name {name}");

        if (page == null)
        {
            var scene = GD.Load<PackedScene>($"res://src/thriveopedia/pages/Thriveopedia{name}Page.tscn");
            page = scene.Instantiate<IThriveopediaPage>();

            if (page == null)
            {
                GD.PrintErr($"Failed to load Thriveopedia page {name} due to scene instantiate failure");
                return;
            }
        }

        if (page.ParentPageName != null && page.ParentPageName != "CurrentStage" &&
            allPages.Keys.All(p => p.PageName != page.ParentPageName))
        {
            throw new InvalidOperationException($"Attempted to add page with name {name} before parent was added");
        }

        // If pages are added after the game is set, we want them to also get the info
        page.CurrentGame = CurrentGame;

        page.PageNode.Connect(ThriveopediaPage.SignalName.OnSceneChanged,
            new Callable(this, nameof(HandleSceneChanged)));
        pageContainer.AddChild(page.PageNode);

        var treeItem = CreateTreeItem(page, page.ParentPageName);
        treeItem.Collapsed = page.StartsCollapsed;
        allPages.Add(page, treeItem);

        // Stage pages should not be visible in the tree as they are handled by the selection dropdown
        // However, the TreeItem is still created to avoid problems with allPages
        if (page is ThriveopediaStagePage)
            treeItem.Visible = false;

        page.Hide();

        presearchCache = false;
    }

    /// <summary>
    ///   Removes a page that should no longer be shown. Will delete the page node.
    /// </summary>
    /// <param name="page">Page to delete</param>
    private void RemovePage(IThriveopediaPage page)
    {
        if (!allPages.Keys.Contains(page))
            throw new InvalidOperationException("Attempted to delete a non-existent page");

        if (page == SelectedPage)
        {
            GD.Print("Deleting selected page, will unselect it");
            SelectedPage = homePage;

            // A transient page may have been deleted already by unselecting it
            if (IsTransientPage(page) && !allPages.ContainsKey(page))
                return;
        }

        if (!allPages.TryGetValue(page, out var item))
            throw new InvalidOperationException("Attempted to delete a non-existent page");

        if (!allPages.Remove(page))
            throw new InvalidOperationException("Attempted to delete a non-existent page");

        // Remove the tree item
        // Note: this is unsafe if the item has any children! So most nested items need to be removed first.
#if DEBUG
        foreach (var treeItem in item.GetChildren())
        {
            GD.PrintErr("When removing tree item, found child: ", treeItem.GetText(0));
        }

#endif

        item.Free();

        // Remove the actual page node
        pageContainer.RemoveChild(page.PageNode);
        page.PageNode.QueueFree();
    }

    private void RemoveTransientPages(bool evenPinned)
    {
        var temp = new List<IThriveopediaPage>();

        foreach (var page in allPages.Keys)
        {
            if (IsTransientPage(page) && (evenPinned || !((ITransientPage)page).Pinned))
            {
                temp.Add(page);
            }
        }

        foreach (var page in temp)
        {
            RemovePage(page);
        }
    }

    private bool RemovePageIfExists(string title)
    {
        foreach (var pair in allPages)
        {
            if (pair.Key.PageName == title)
            {
                RemovePage(pair.Key);
                return true;
            }
        }

        return false;
    }

    private void AddStageDropdown()
    {
        // Makes use of a basically undocumented Godot feature to add a dropdown menu to the tree
        // TODO: it would be a lot nicer to only use documented features as when this blows up we are not going to
        // have a fun time

        var root = allPages[GetPage("WikiRoot")];

        var treeItem = pageTree.CreateItem(root, 0);
        treeItem.SetCellMode(0, TreeItem.TreeCellMode.Range);
        treeItem.SetEditable(0, true);

        Stage[] allStages = Enum.GetValues<Stage>();
        var optionsText = new LocalizedStringBuilder();

        for (int i = 0; i < allStages.Length; ++i)
        {
            if (i != 0)
                optionsText.Append(',');

            optionsText.Append(new LocalizedString(allStages[i].GetAttribute<DescriptionAttribute>().Description));
        }

        treeItem.SetText(0, optionsText.ToString());

        stageDropdown = treeItem;

        OnSelectedStageUpdated(false);
    }

    private void OnSelectedStageUpdated(bool updatePage)
    {
        // Triggers when the stage dropdown has been edited
        var item = pageTree.GetEdited();

        currentSelectedStage = item != null ? (Stage)item.GetRange(0) : Stage.MicrobeStage;

        foreach (var treeItem in allPages.Values)
        {
            IThriveopediaPage? page = null;

            // Skip over any TreeItems that are not in the list of pages
            foreach (var existingPage in allPages)
            {
                if (existingPage.Value == treeItem)
                {
                    page = existingPage.Key;
                    break;
                }
            }

            if (page is ThriveopediaWikiPage wikiPage)
            {
                var restrictedTo = wikiPage.PageContent.RestrictedToStages;

                if (restrictedTo == null)
                    continue;

                treeItem.Visible = restrictedTo.Contains(currentSelectedStage);

                wikiPage.VisibleInTree = treeItem.Visible;
            }
        }

        foreach (var page in allPages.Keys)
        {
            if (page is ThriveopediaWikiPage wikiPage)
            {
                wikiPage.OnSelectedStageChanged();
            }
        }

        if (updatePage)
        {
            OpenCurrentStagePage();
        }
    }

    private void OpenCurrentStagePage()
    {
        var pageName = currentSelectedStage.ToString().ToLowerInvariant()
            .Replace("stage", "_stage");

        ThriveopediaManager.OpenPage(pageName);
    }

    /// <summary>
    ///   Creates an item in the page tree associated with a page.
    /// </summary>
    /// <param name="page">The page the item will link to</param>
    /// <param name="parentName">The name of the page's parent if applicable</param>
    /// <returns>An item in the page tree which links to the given page</returns>
    private TreeItem CreateTreeItem(IThriveopediaPage page, string? parentName = null)
    {
        TreeItem? parent;
        if (parentName == "CurrentStage")
        {
            parent = stageDropdown;
        }
        else
        {
            parent = parentName != null ? allPages[GetPage(parentName)] : null;
        }

        var pageInTree = pageTree.CreateItem(parent);

        UpdatePageInTree(pageInTree, page);

        return pageInTree;
    }

    private void UpdatePageInTree(TreeItem item, IThriveopediaPage page)
    {
        // Godot doesn't appear to have a left margin for text in items, so add some manual padding
        item.SetText(0, "  " + page.TranslatedPageName);
    }

    /// <summary>
    ///   Selects an item in the page tree without initiating an item selected signal.
    /// </summary>
    /// <param name="page">The page to select</param>
    private void SelectInTreeWithoutEvent(IThriveopediaPage page)
    {
        // Block signals during selection to prevent running code twice, then reattach them
        pageTree.SetBlockSignals(true);
        allPages[page].Select(0);
        pageTree.SetBlockSignals(false);
    }

    private void OnPageSelectedFromPageTree()
    {
        var selected = pageTree.GetSelected();

        if (selected == stageDropdown)
        {
            OpenCurrentStagePage();
            return;
        }

        foreach (var page in allPages)
        {
            if (page.Value == selected)
            {
                ChangePage(page.Key.PageName);
                return;
            }
        }

        GD.PrintErr("Failed to find selected page to activate");
    }

    /// <summary>
    ///   Opens an existing Thriveopedia page, optionally adding it to the page history.
    /// </summary>
    /// <param name="pageName">The name of the page</param>
    /// <param name="addToHistory">Whether this page should be added to the history</param>
    /// <param name="clearFuture">Whether this operation should clear the page future</param>
    /// <param name="playSound">If true, plays a sound for switching pages</param>
    private void ChangePage(string pageName, bool addToHistory, bool clearFuture, bool playSound = true)
    {
        if (playSound)
            GUICommon.Instance.PlayButtonPressSound();

        if (pageName == SelectedPage.PageName)
            return;

        var page = GetPage(pageName);

        ExpandParents(page);

        if (addToHistory)
            pageHistory.Push(page);

        if (clearFuture)
            pageFuture.Clear();

        SelectedPage = page;
    }

    /// <summary>
    ///   Expands all parents of this page in the tree so that it's visible.
    /// </summary>
    private void ExpandParents(IThriveopediaPage page)
    {
        var parent = allPages.FirstOrDefault(p => p.Key.PageName == page.ParentPageName);

        if (parent.Key == null)
            return;

        parent.Value.Collapsed = false;
        ExpandParents(parent.Key);
    }

    private void OnCollapseTreePressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        treeCollapsed = !treeCollapsed;

        if (treeCollapsed)
        {
            pageTreeContainerAnim.Play("Collapse");
        }
        else
        {
            pageTreeContainerAnim.Play("Expand");
        }
    }

    private void OnTreeCollapseStateChanged()
    {
        foreach (var page in allPages.Keys)
        {
            page.OnNavigationPanelSizeChanged(pageTreeContainer.Visible);
        }
    }

    private void OnHomePressed()
    {
        ChangePage(homePage.PageName);
    }

    private void OnBackPressed()
    {
        pageFuture.Push(pageHistory.Pop());

        var targetPage = pageHistory.Peek();

        if (IsTransientPage(targetPage) && !allPages.ContainsKey(targetPage))
        {
            GD.Print("Restoring transient page for navigation");

            // Reload the page and update history reference
            pageHistory.Pop();
            pageHistory.Push(GetPage(targetPage.PageName));
        }

        ChangePage(pageHistory.Peek().PageName, false, false);
    }

    private void OnForwardPressed()
    {
        var targetPage = pageFuture.Pop();

        // TODO: handling for removed species page here
        if (IsTransientPage(targetPage) && !allPages.ContainsKey(targetPage))
        {
            GD.Print("Restoring transient page for navigation");
            targetPage = GetPage(targetPage.PageName);
        }

        ChangePage(targetPage.PageName, true, false);
    }

    private bool IsTransientPage(IThriveopediaPage page)
    {
        if (page is ITransientPage)
        {
            return true;
        }

        return false;
    }

    private void OnSearchUpdated(string newText)
    {
        isSearchDirty = true;
        currentSearchText = newText;
        searchTimer = 0;
    }

    private void BeginBackgroundSearch()
    {
        if (!isSearchDirty)
            return;

        if (runningBackgroundSearch)
        {
            requestingNewSearch = true;
            return;
        }

        runningBackgroundSearch = true;

        if (!presearchCache)
        {
            // Cache the translated strings from GODOT to C#
            foreach (var page in allPages)
            {
                _ = page.Key.TranslatedAdditionalSearchContent;
                _ = page.Key.TranslatedPageBody;
                _ = page.Key.TranslatedPageName;
            }

            presearchCache = true;
        }

        isSearchDirty = false;
        string text = currentSearchText.ToLower(CultureInfo.CurrentCulture);

        TaskExecutor.Instance.AddTask(new Task(() => DoBackgroundPageSearch(text)));
    }

    private void DoBackgroundPageSearch(string newText)
    {
        lock (backgroundThreadArrayLock)
        {
            if (allPages.Count > searchDistanceArray.Length)
            {
                searchDistanceArray = new int[allPages.Count];
                visibilityArray = new bool[allPages.Count];
            }

            int lowestRawError = int.MaxValue;

            int iterator = 0;
            foreach (var page in allPages)
            {
                string pageName = page.Key.TranslatedPageName.ToLower(CultureInfo.CurrentCulture);

                int costbetween = StringUtils.DoStringCostBetween(pageName, newText);

                lowestRawError = Math.Min(lowestRawError, costbetween);

                // removes the error from strings being bigger than the search text
                searchDistanceArray[iterator] = costbetween - Math.Max(0, pageName.Length - newText.Length);
                visibilityArray[iterator] = false;
                ++iterator;
            }

            // A threshold for similar results
            var costThreshold = searchDistanceArray.Take(allPages.Count).Min() + 1;
            bool titleSearchOnly = lowestRawError < 2;

            iterator = 0;
            foreach (var page in allPages)
            {
                // TODO: maybe switch ToLower with something else since it does return "a copy"
                // when it should just directly edit the string

                bool visible = false;

                string pageName = page.Key.TranslatedPageName.ToLower(CultureInfo.CurrentCulture);
                if (newText == string.Empty
                    || searchDistanceArray[iterator] <= costThreshold || pageName.Contains(newText))
                {
                    visible = true;
                }

                if (!visible && !titleSearchOnly)
                {
                    string? pageContent = page.Key.TranslatedPageBody?.ToLower(CultureInfo.CurrentCulture);
                    string? additionalContent =
                        page.Key.TranslatedAdditionalSearchContent?.ToLower(CultureInfo.CurrentCulture);
                    if ((pageContent != null && pageContent.Contains(newText))
                        || (additionalContent != null && additionalContent.Contains(newText)))
                    {
                        visible = true;
                    }
                }

                visibilityArray[iterator] = visible;
                ++iterator;
            }
        }

        Invoke.Instance.Queue(ApplyVisibilityResults);
    }

    private void ApplyVisibilityResults()
    {
        stageDropdown.Visible = false;

        lock (backgroundThreadArrayLock)
        {
            // a fail check incase a new page was added in between calculating visibility and applying
            bool countfail = allPages.Count > visibilityArray.Length;
            int iterator = 0;
            foreach (var page in allPages)
            {
                bool isVisible = countfail ? true : visibilityArray[iterator];

                if (isVisible && page.Key is ThriveopediaStagePage)
                {
                    // A stage page was found, so the stage dropdown should be shown (instead of individual pages)
                    isVisible = false;

                    if (!stageDropdown.Visible)
                    {
                        stageDropdown.Visible = true;
                        SetParentPagesVisibility(stageDropdown, true);
                    }
                }

                page.Value.Visible = isVisible;
                if (isVisible)
                {
                    SetParentPagesVisibility(page.Value, true);
                }

                ++iterator;
            }
        }

        if (requestingNewSearch)
        {
            isSearchDirty = false;
            TaskExecutor.Instance.AddTask(new Task(() => DoBackgroundPageSearch(currentSearchText)));
            requestingNewSearch = false;
        }
        else
        {
            runningBackgroundSearch = false;
        }
    }

    /// <summary>
    ///   Recursively sets visibility of parent pages
    /// </summary>
    private void SetParentPagesVisibility(TreeItem item, bool visible)
    {
        var parent = item.GetParent();

        if (parent != null)
        {
            parent.Visible = visible;
            SetParentPagesVisibility(parent, visible);
        }
    }

    /// <summary>
    ///   Recursively gets all descendants of this page in the page tree.
    /// </summary>
    private IEnumerable<IThriveopediaPage> GetAllChildren(IThriveopediaPage page)
    {
        var directChildren = allPages.Keys.Where(p => p.ParentPageName == page.PageName);

        foreach (var directChild in directChildren)
        {
            yield return directChild;

            foreach (var descendant in GetAllChildren(directChild))
            {
                yield return descendant;
            }
        }
    }

    private void OnViewOnlinePressed()
    {
        if (SelectedPage is ThriveopediaWikiPage wikiPage)
        {
            OS.ShellOpen(wikiPage.Url);
        }
    }

    private void HandleSceneChanged()
    {
        EmitSignal(SignalName.OnSceneChanged);
    }

    private void OnClosePressed()
    {
        GUICommon.Instance.PlayButtonPressSound();

        Exit();
    }

    private void Exit()
    {
        EmitSignal(SignalName.OnThriveopediaClosed);
    }

    private void OnTranslationsChanged()
    {
        foreach (var page in allPages)
        {
            UpdatePageInTree(page.Value, page.Key);
        }

        presearchCache = false;
    }

    private void PrintErrorAboutCurrentGame()
    {
        GD.PrintErr("Thriveopedia doesn't have current game data set yet, but it was already needed");
    }
}
