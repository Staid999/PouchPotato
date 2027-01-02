using System.Reflection;
using System.Runtime.CompilerServices;
using PouchPotato.Shared;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Modding.Custom;
using SPTarkov.Server.Web;
using Path = System.IO.Path; // SPT has a Path as well.

namespace PouchPotato;

public record ModMetadata : IModMetadata, IModBlazorMetadata
{
    public string ModGuid { get; init; } = "com.staid.pouchpotato";
    public string Name { get; init; } = "Pouch Potato";
    public string Author { get; init; } = "PouchPotato";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.3.0-alpha.1");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; }

    // Lists the mod under Mod Pages in SIC. The page itself is PouchPage.razor.
    public string? HomePage { get; init; } = "/pouch-potato";
    public string? HomePageDescription { get; init; } = "Choose which pouches are sold, their size, price, trader, texture and background colour.";
    public string? WWWRootUrl { get; init; }
}

[Injectable(TypePriority = 499999)]
public class PouchPotatoMod(PouchService pouches) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        pouches.Load();
        return Task.CompletedTask;
    }
}

/// <summary>Some mods add their own pockets, secure containers or items after this one has loaded. Those are done here.</summary>
[Injectable(TypePriority = 1500000)]
public class PouchPotatoLate(PouchService pouches) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        pouches.SetSpecialSlots();
        pouches.SetSpecialItems();
        pouches.SetSecureContainers();
        return Task.CompletedTask;
    }
}

/// <summary>Adds the pouches when the server starts, and applies changed settings while it runs.</summary>
[Injectable(InjectionType.Singleton)]
public class PouchService(
    TemplateTable templates,
    TradersTable traders,
    CustomItemService customItems,
    FenceService fence,
    SaveServer saves,
    TraderConfig traderConfig,
    ISptLogger<PouchService> logger)
{
    // Game IDs
    private const string Sicc = "5d235bb686f77443f4331278";
    private const string SimpleContainer = "5795f317245977243854e041";
    private const string SecureContainer = "5448bf274bdc2dfc2f8b456a";
    private const string ContainersHandbook = "5b5f6fa186f77409407a7eb7";
    private const string Roubles = "5449016a4bdc2d6f028b456f";
    private const string PlateCase = "67600929bd0a0549d70993f6";
    private const string AmmoBoxes = "543be5cb4bdc2deb348b4568";
    private const string Anything = "54009119af1c881c07000029"; // The category that every item is in.

    /// <summary>What a pouch accepts. With a source case, it also accepts whatever that case does on this server.</summary>
    private sealed record Contents(string ShortName, string? OldMod, string[] Allowed, string[] Excluded, string? SourceCase = null);

    private static readonly Dictionary<string, Contents> ContentsOf = new()
    {
        ["magazines"] = new("Mags", "MagazinePouch", ["5448bc234bdc2d3c308b4569"], [], "5c127c4486f7745625356c13"),
        ["grenades"] = new("Nades", "GrenadePouch", ["543be6564bdc2df4348b4568"], [], "5e2af55f86f7746d4159f07c"),
        ["plates"] = new("Plates", "PlatePouch", ["644120aa86ffbe10ee032b6f"], [], PlateCase),
        ["ammo"] = new("Ammo", "AmmoPouch", ["5485a8684bdc2da71d8b4567"], [], "5aafbde786f774389d0cbc0f"),

        // The game counts magazines as attachments, but those have their own pouch.
        ["attachments"] = new("Mods", "AttachmentPouch", ["5448fe124bdc2da5018b4567"],
            ["5448bc234bdc2d3c308b4569", "610720f290b75a49ff2e5e25", "627a137bf21bc425b06ab944"]),
        ["meds"] = new("Meds", "MedicalSICC",
        [
            "543be5664bdd2dd4348b4569", "5448f39d4bdc2d0a728b4568", "5448f3a14bdc2d27728b4569",
            "5448f3a64bdc2d60728b456a", "5448f3ac4bdc2dce718b4569", "57864c8c245977548867e7f1",
        ], []),
        ["snacks"] = new("Snacks", "SnackPack", ["543be6674bdc2df1348b4569"], []),

        // The same as the game's Lucky Scav Junk box.
        ["junk"] = new("Junk", null, ["5448eb774bdc2d0a728b4567"], [], "5b7c710788a4506dec015957"),

        // SetSpecialItems fills this one in, from the special slots.
        [Pouches.Special] = new("SIP", null, [], []),
    };

    private static readonly Dictionary<string, string> TraderIds = new()
    {
        ["Prapor"] = "54cb50c76803fa8b248b4571",
        ["Therapist"] = "54cb57776803fa99248b456e",
        ["Skier"] = "58330581ace78e27b8b10cee",
        ["Peacekeeper"] = "5935c25fb3acc3127c3d8cd9",
        ["Mechanic"] = "5a7c2eca46aef81a7ca2145d",
        ["Ragman"] = "5ac3b934156ae10c4430e83c",
        ["Jaeger"] = "5c0647fdd443bc2504c2d371",
        ["Ref"] = "6617beeaa9cfa777ca915b7c",
        [Pouches.Fence] = "579dc571d53a0658a154fbec",
    };

    private readonly Lock _gate = new();

    // What each type of pouch is sold for, and by whom. Fence's are kept apart.
    private readonly Dictionary<string, (Trader Trader, MongoId TraderId, List<Offer> Offers)> _atTraders = [];

    // Offers that had too few at the last look, and how many they should have.
    private Dictionary<MongoId, int> _toRefill = [];

    // Pouches this mod added. One that a separate mod already provides is left alone.
    private readonly HashSet<string> _mine = [];
    private Dictionary<string, PouchSettings> _settings = SettingsFile.Defaults();

    // What each secure container accepted before this mod changed it, and the list this mod put there instead.
    private readonly Dictionary<GridProperties, (List<GridFilter> Before, List<GridFilter>? Ours)> _secureRules = new(ReferenceEqualityComparer.Instance);
    private DateTime _lastChange;
    private Timer? _watch;
    private Timer? _watchStock;

    /// <summary>The settings in use right now.</summary>
    public IReadOnlyDictionary<string, PouchSettings> Settings
    {
        get
        {
            lock (_gate)
            {
                return _settings;
            }
        }
    }

    /// <summary>Raised after settings change, from whichever place changed them.</summary>
    public event Action? Changed;

    public string ConfigFile { get; } =
        Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "", "config.json");

    private FenceShelf Fence => field ??= new FenceShelf(
        fence, Path.Combine(Path.GetDirectoryName(ConfigFile)!, "fence-stock.json"), problem => logger.Error($"[Pouch Potato] {problem}"));

    public void Load()
    {
        lock (_gate)
        {
            _settings = ReadAtStart();
            var everything = new List<Look>();
            foreach (var pouch in Pouches.All)
            {
                var s = _settings[pouch.Key];
                var contents = ContentsOf[pouch.Key];
                var looks = Looks.ByPouch[pouch.Key];
                if (looks.Any(l => templates.Items.ContainsKey(l.PouchId)))
                {
                    logger.Error(contents.OldMod is null
                        ? $"[Pouch Potato] {pouch.Title}: another mod already adds these pouches, so it is used instead of these settings."
                        : $"[Pouch Potato] {pouch.Title}: the separate {contents.OldMod} mod is still installed, so it is used instead of these settings. Stop the server and delete the user\\mods\\{contents.OldMod} folder.");
                    continue;
                }

                var added = looks.Where(l => Create(l, contents, s, IsForSale(pouch, l, s))).ToList();
                if (added.Count == 0)
                {
                    continue;
                }

                _mine.Add(pouch.Key);
                everything.AddRange(added);
                SetColour(pouch, s.Colour);
                SetName(pouch, s);
                Sell(pouch, s);
                logger.Info($"[Pouch Potato] {Describe(pouch, s)}");
            }

            AllowInContainers(everything);
            SetSpecialSlots();
            SetSpecialItems();
            KeepFromFence([.. everything.Select(look => (MongoId)look.PouchId)]);
        }

        // F12 and SIC both save to config.json. Watching it means either one takes effect without a server restart.
        _watch = new Timer(_ => ReadIfChanged(), null, 250, 250);

        // A purchase has to be on the shelf before the player's game asks for it again, which is a moment later.
        _watchStock = new Timer(_ =>
        {
            lock (_gate)
            {
                CountStock();
                Fence.Update();
            }
        }, null, 250, 50);
    }

    /// <summary>Uses new settings at once. Players see the trader's side when they reopen the trader, and the rest after restarting the game.</summary>
    public void Apply(IReadOnlyDictionary<string, PouchSettings> settings)
    {
        lock (_gate)
        {
            var before = _settings;
            _settings = new Dictionary<string, PouchSettings>(settings);
            foreach (var pouch in Pouches.All.Where(p => _mine.Contains(p.Key) && before[p.Key] != settings[p.Key]))
            {
                var was = before[pouch.Key];
                var now = settings[pouch.Key];
                foreach (var look in Looks.ByPouch[pouch.Key])
                {
                    if (templates.Items.TryGetValue(look.PouchId, out var item) && item.Properties is { } properties)
                    {
                        properties.CanSellOnRagfair = IsForSale(pouch, look, now);
                        properties.CanRequireOnRagfair = IsForSale(pouch, look, now);
                        foreach (var grid in properties.Grids ?? [])
                        {
                            grid.Properties!.CellsH = now.Width;
                            grid.Properties.CellsV = now.Height;
                        }
                    }
                }

                if (was.Colour != now.Colour)
                {
                    SetColour(pouch, now.Colour);
                }

                SetName(pouch, now);

                StopSelling(pouch, was.Trader);
                Sell(pouch, now);
                logger.Info($"[Pouch Potato] Changed. {Describe(pouch, now)}");
            }

            SetSpecialSlots();
            SetSpecialItems();
            if (_secureRules.Count > 0 && Pouches.All.Any(p => before[p.Key].SecureContainer != settings[p.Key].SecureContainer))
            {
                SetSecureContainers();
            }

            Changed?.Invoke();
        }
    }

    /// <summary>Writes config.json and uses the new settings at once.</summary>
    public void Save(IReadOnlyDictionary<string, PouchSettings> settings)
    {
        lock (_gate)
        {
            SettingsFile.Write(ConfigFile, settings);
            _lastChange = File.GetLastWriteTimeUtc(ConfigFile);
            Apply(settings);
        }
    }

    /// <summary>What config.json holds. An error here would stop SIC from listing any mod, so a damaged file gives the settings in use.</summary>
    public IReadOnlyDictionary<string, PouchSettings> SavedSettings()
    {
        try
        {
            return SettingsFile.Read(ConfigFile, _ => { });
        }
        catch (Exception)
        {
            return Settings; // Already in the server log.
        }
    }

    private Dictionary<string, PouchSettings> ReadConfig() =>
        SettingsFile.Read(ConfigFile, problem => logger.Error($"[Pouch Potato] config.json: {problem}"));

    private Dictionary<string, PouchSettings> ReadAtStart()
    {
        try
        {
            if (!File.Exists(ConfigFile))
            {
                SettingsFile.Write(ConfigFile, SettingsFile.Defaults());
            }

            var settings = ReadConfig();
            if (SettingsFile.NeedsUpdating(ConfigFile))
            {
                SettingsFile.Write(ConfigFile, settings);
            }

            _lastChange = File.GetLastWriteTimeUtc(ConfigFile);
            return settings;
        }
        catch (Exception e)
        {
            logger.Error($"[Pouch Potato] Problem reading config.json, using default settings: {e.Message}");
            return SettingsFile.Defaults();
        }
    }

    // Runs a few times a second, so it only looks at the file's time unless that is new.
    private void ReadIfChanged()
    {
        lock (_gate)
        {
            try
            {
                var changed = File.Exists(ConfigFile) ? File.GetLastWriteTimeUtc(ConfigFile) : _lastChange;
                if (changed != _lastChange)
                {
                    var settings = ReadConfig();
                    _lastChange = changed;
                    Apply(settings);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still being written. The next look will get it.
            }
            catch (Exception e)
            {
                _lastChange = File.GetLastWriteTimeUtc(ConfigFile);
                logger.Error($"[Pouch Potato] config.json changed but could not be used, so nothing was changed: {e.Message}");
            }
        }
    }

    // With only one variation on, that is just the chosen one.
    private static bool IsForSale(PouchType pouch, Look look, PouchSettings s) =>
        s.IsSold && (!s.OnlyOneVariation || look == Looks.ByPouch[pouch.Key][Array.IndexOf(pouch.Variations, s.Variation)]);

    private static string Describe(PouchType pouch, PouchSettings s) =>
        !s.Enabled ? $"{pouch.Title}: off. Not for sale, but any you already own keep working."
        : !s.IsSold ? $"{pouch.Title}: no barter item is picked, so it is not for sale yet. Any you already own keep working."
        : $"{pouch.Title}: {(s.OnlyOneVariation ? $"only {s.Variation}" : $"{pouch.Variations.Length} variations")}, {s.Width}x{s.Height} ({s.Width * s.Height} slots), {Cost(s)} at {s.Trader} LL{Pouches.LevelAt(s.Trader, s.LoyaltyLevel)}, {s.Stock} in stock{(s.SpecialSlot ? ", fits in special slots" : "")}{(s.Weightless ? ", weightless contents" : "")}{(s.PouchesInside ? ", pouches fit inside" : "")}";

    // For the log, like "2000000 roubles each or 2 x Bolts".
    private static string Cost(PouchSettings s) => string.Join(" or ", new[]
    {
        Payments.TakesRoubles(s.Payment) ? $"{s.Price} roubles each" : null,
        Payments.TakesBarter(s.Payment) && s.Barter.Chosen.Any() ? s.Barter.ToString() : null,
    }.Where(cost => cost is not null));

    // Pouches and variations that are not for sale are still created. Without them, the ones players own would leave their stash.
    private bool Create(Look look, Contents contents, PouchSettings s, bool forSale)
    {
        var result = customItems.CreateItemFromClone(new NewItemFromCloneDetails
        {
            ItemTplToClone = Sicc,
            NewId = look.PouchId,
            NewItemName = look.ItemName,
            ParentId = SimpleContainer,
            HandbookParentId = ContainersHandbook,
            HandbookPriceRoubles = s.Price,
            FleaPriceRoubles = s.Price,
            OverrideProperties = new TemplateItemProperties
            {
                ExaminedByDefault = true,
                CanSellOnRagfair = forSale,
                CanRequireOnRagfair = forSale,
                Prefab = new Prefab { Path = look.Bundle, Rcid = "" },
                Grids = new List<Grid>
                {
                    new()
                    {
                        Name = "main",
                        Id = look.GridId,
                        Parent = look.PouchId,
                        Prototype = "55d329c24bdc2d892f8b4567",
                        Properties = new GridProperties
                        {
                            CellsH = s.Width,
                            CellsV = s.Height,
                            MinCount = 0,
                            MaxCount = 0,
                            MaxWeight = 0,
                            IsSortingTable = false,
                            Filters = new List<GridFilter> { FilterFor(contents) },
                        },
                    },
                },
            },
            Locales = new Dictionary<string, LocaleDetails>
            {
                ["en"] = new() { Name = look.Name, ShortName = contents.ShortName, Description = look.Description },
            },
        }, Assembly.GetExecutingAssembly());

        if (!result.Success)
        {
            logger.Error($"[Pouch Potato] {look.Name} not added: {string.Join("; ", result.Errors)}");
        }

        return result.Success;
    }

    // What a pouch accepts, with the lists of the game's own case for those items added.
    private GridFilter FilterFor(Contents contents)
    {
        var allowed = contents.Allowed.Select(id => (MongoId)id).ToHashSet();
        var excluded = contents.Excluded.Select(id => (MongoId)id).ToHashSet();
        if (contents.SourceCase is { } id && templates.Items.TryGetValue(id, out var source))
        {
            foreach (var filter in FiltersOf(source))
            {
                allowed.UnionWith(filter.Filter ?? []);
                excluded.UnionWith(filter.ExcludedFilter ?? []);
            }
        }

        return new GridFilter { Filter = allowed, ExcludedFilter = excluded };
    }

    /// <summary>Lets the chosen pouches, and only those, into the special slots of every kind of pockets.</summary>
    public void SetSpecialSlots()
    {
        lock (_gate)
        {
            var allowed = new HashSet<MongoId>();
            var refused = new HashSet<MongoId>();
            foreach (var pouch in Pouches.All.Where(p => _mine.Contains(p.Key)))
            {
                (_settings[pouch.Key].SpecialSlot ? allowed : refused).UnionWith(Looks.ByPouch[pouch.Key].Select(l => (MongoId)l.PouchId));
            }

            foreach (var filter in SpecialSlotFilters())
            {
                if (filter.Filter is not { Count: > 0 })
                {
                    continue; // An empty list means anything, so it must stay empty.
                }

                // The server may be sending this list to a player, so it is replaced rather than edited.
                var items = new HashSet<MongoId>(filter.Filter ?? []);
                items.ExceptWith(refused);
                items.UnionWith(allowed);
                filter.Filter = items;
            }
        }
    }

    /// <summary>
    /// Lets the Special Items pouch hold whatever the special slots take on this server. Nothing is listed here, so new
    /// items from a game update or another mod go in by themselves. This mod's other pouches only do with the setting for it
    /// on, and only the ones that fit in special slots themselves. Unique quest
    /// items like The Eye, which the game keeps in special slots only, stay out.
    /// </summary>
    public void SetSpecialItems()
    {
        lock (_gate)
        {
            if (!_mine.Contains(Pouches.Special))
            {
                return;
            }

            var self = Looks.ByPouch[Pouches.Special].Select(l => (MongoId)l.PouchId).ToHashSet();
            var allowed = new HashSet<MongoId>();
            foreach (var filter in SpecialSlotFilters())
            {
                allowed.UnionWith(filter.Filter is { Count: > 0 } some ? some : [Anything]); // An empty list means that.
            }

            var excluded = templates.Items.Where(i => i.Value.Properties?.IsSpecialSlotOnly == true).Select(i => i.Key).ToHashSet();
            foreach (var (key, looks) in Looks.ByPouch)
            {
                var goesIn = key != Pouches.Special && _settings[Pouches.Special].PouchesInside && _settings[key].SpecialSlot;
                (goesIn ? allowed : excluded).UnionWith(looks.Select(l => (MongoId)l.PouchId));
            }

            allowed.ExceptWith(excluded);
            if (allowed.Count == 0)
            {
                allowed.UnionWith(self); // An empty list would mean anything.
            }

            foreach (var id in self)
            {
                foreach (var grid in templates.Items.GetValueOrDefault(id)?.Properties?.Grids ?? [])
                {
                    // The server may be sending the old list to a player, so it is replaced rather than edited.
                    grid.Properties!.Filters = new List<GridFilter> { new() { Filter = [.. allowed], ExcludedFilter = [.. excluded] } };
                }
            }
        }
    }

    private IEnumerable<SlotFilter> SpecialSlotFilters() => templates.Items.Values
        .SelectMany(item => item.Properties?.Slots ?? [])
        .Where(slot => slot.Name?.StartsWith("SpecialSlot", StringComparison.OrdinalIgnoreCase) == true)
        .SelectMany(slot => slot.Properties?.Filters ?? []);

    // Only cosmetic, so a problem here must not stop the mod.
    private void SetColour(PouchType pouch, string colour)
    {
        try
        {
            ApplyColour(pouch, colour);
        }
        catch (Exception e)
        {
            logger.Error($"[Pouch Potato] {pouch.Title}: could not set the background colour: {e.Message}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ApplyColour(PouchType pouch, string colour)
    {
        var name = Pouches.Colours.First(c => c.Key == colour).Value;
        foreach (var look in Looks.ByPouch[pouch.Key])
        {
            if (templates.Items.TryGetValue(look.PouchId, out var item) && item.Properties is { } properties)
            {
                properties.BackgroundColor = name;
            }
        }
    }

    // The game adds up the weight and draws the SPEC label. The other half of the mod looks for this name there.
    private void SetName(PouchType pouch, PouchSettings s)
    {
        var usual = templates.Items[Sicc].Properties?.Name;
        foreach (var look in Looks.ByPouch[pouch.Key])
        {
            if (templates.Items.TryGetValue(look.PouchId, out var item) && item.Properties is { } properties)
            {
                properties.Name = Pouches.MarkedName(s.Weightless, s.SpecialSlot) ?? usual;
            }
        }
    }

    // The pouches can go anywhere that names the S I C C pouch. Secure containers have a setting, so not those.
    private void AllowInContainers(List<Look> looks)
    {
        foreach (var item in templates.Items.Values)
        {
            if (item.Parent.ToString() == SecureContainer)
            {
                continue;
            }

            foreach (var filter in FiltersOf(item))
            {
                // An empty allow list means "anything", so it must stay empty.
                if (filter.Filter is { Count: > 0 } allowed && allowed.Contains(Sicc))
                {
                    foreach (var look in looks)
                    {
                        allowed.Add(look.PouchId);
                    }
                }

                if (filter.ExcludedFilter?.Contains(Sicc) == true)
                {
                    foreach (var look in looks)
                    {
                        filter.ExcludedFilter.Add(look.PouchId);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Lets the chosen pouches, and everything those can hold, into every secure container. The game bans ammo,
    /// magazines and some attachments there, and a pouch is no use in one if what is inside it is banned. The other
    /// pouches are kept out, and what they hold follows the rules the containers had before this mod.
    /// </summary>
    public void SetSecureContainers()
    {
        lock (_gate)
        {
            try
            {
                var (containers, lifted) = ChangeSecureContainers();
                var inside = Pouches.All.Where(p => _settings[p.Key].SecureContainer).Select(p => p.Title).ToList();
                logger.Info($"[Pouch Potato] Secure containers ({containers}) accept: {(inside.Count == 0 ? "no pouches" : string.Join(", ", inside))}. {lifted} bans lifted.");
            }
            catch (Exception e)
            {
                logger.Error($"[Pouch Potato] Could not change what secure containers accept: {e.Message}");
            }
        }
    }

    private (int Containers, int Lifted) ChangeSecureContainers()
    {
        // Filters name single items or whole categories. Every item and category has a parent category.
        var parentOf = templates.Items.ToDictionary(i => i.Key.ToString(), i => i.Value.Parent.ToString());
        var childrenOf = parentOf.ToLookup(i => i.Value, i => i.Key);

        var wanted = new HashSet<string>();
        var refused = new HashSet<string>();
        var exceptions = new HashSet<string>(); // Magazines are attachments, for one, but attachment pouches don't take them.
        var pouchIds = Looks.ByPouch.Values.SelectMany(looks => looks).Select(look => look.PouchId).ToHashSet(); // Each has its own setting.
        foreach (var type in Pouches.All)
        {
            var isIn = _settings[type.Key].SecureContainer;
            foreach (var look in Looks.ByPouch[type.Key])
            {
                if (!templates.Items.TryGetValue(look.PouchId, out var pouch))
                {
                    continue;
                }

                (isIn ? wanted : refused).Add(look.PouchId);
                foreach (var filter in isIn ? FiltersOf(pouch) : [])
                {
                    // Another mod can let everything into special slots. That must not lift every ban here as well.
                    wanted.UnionWith((filter.Filter ?? []).Select(id => id.ToString()).Where(id => id != Anything && !pouchIds.Contains(id)));
                    if (type.Key != Pouches.Special) // What that one leaves out is only about its own contents.
                    {
                        exceptions.UnionWith((filter.ExcludedFilter ?? []).Select(id => id.ToString()));
                    }
                }
            }

            if (isIn && type.Key == "ammo")
            {
                wanted.Add(AmmoBoxes);
            }
        }

        exceptions.ExceptWith(wanted);

        // The categories that something wanted, or an exception, is in.
        var above = new HashSet<string>();
        foreach (var id in wanted.Concat(exceptions))
        {
            var at = parentOf.GetValueOrDefault(id);
            while (at is not null && above.Add(at))
            {
                at = parentOf.GetValueOrDefault(at);
            }
        }

        bool IsWanted(string id)
        {
            for (string? at = id; at is not null; at = parentOf.GetValueOrDefault(at))
            {
                if (wanted.Contains(at) || exceptions.Contains(at))
                {
                    return wanted.Contains(at); // The closest one counts.
                }
            }

            return false;
        }

        // A banned category that is only partly wanted is swapped for the parts that stay banned. Armour, for
        // example, stays banned when armour plates are let in.
        IEnumerable<string> StillBanned(string id) =>
            above.Contains(id) ? childrenOf[id].SelectMany(child => StillBanned(child))
            : IsWanted(id) ? []
            : [id];

        var containers = 0;
        var lifted = 0;
        foreach (var container in templates.Items.Values.Where(i => i.Parent.ToString() == SecureContainer))
        {
            containers++;
            foreach (var grid in container.Properties?.Grids ?? [])
            {
                if (grid.Properties is not { } properties)
                {
                    continue;
                }

                // Always worked out from the rules before this mod, so switching a pouch off puts them back. If
                // another mod has set its own rules since the last time, those are the ones to start from.
                if (!_secureRules.TryGetValue(properties, out var rules) || !ReferenceEquals(rules.Ours, properties.Filters))
                {
                    rules = (properties.Filters?.ToList() ?? [], null);
                }

                var filters = new List<GridFilter>();
                foreach (var rule in rules.Before)
                {
                    // An empty allow list means "anything", so it must stay empty.
                    var allowed = new HashSet<MongoId>(rule.Filter ?? []);
                    if (allowed.Count > 0)
                    {
                        allowed.UnionWith(wanted.Select(id => (MongoId)id));
                    }

                    var banned = new HashSet<MongoId>(refused.Select(id => (MongoId)id));
                    foreach (var id in (rule.ExcludedFilter ?? []).Select(i => i.ToString()))
                    {
                        if (IsWanted(id) || above.Contains(id))
                        {
                            lifted++;
                        }

                        banned.UnionWith(StillBanned(id).Select(part => (MongoId)part));
                    }

                    filters.Add(rule with { Filter = allowed, ExcludedFilter = banned });
                }

                // Another mod has removed every rule. Keeping a pouch out then needs a rule of its own.
                if (filters.Count == 0 && refused.Count > 0)
                {
                    filters.Add(new GridFilter { Filter = [Anything], ExcludedFilter = [.. refused.Select(id => (MongoId)id)] });
                }

                // The server may be sending the old list to a player, so it is replaced rather than edited.
                properties.Filters = filters;
                _secureRules[properties] = (rules.Before, filters);
            }
        }

        return (containers, lifted);
    }

    private static IEnumerable<GridFilter> FiltersOf(TemplateItem item)
    {
        foreach (var grid in item.Properties?.Grids ?? [])
        {
            foreach (var filter in grid.Properties?.Filters ?? [])
            {
                yield return filter;
            }
        }
    }

    private void Sell(PouchType pouch, PouchSettings s)
    {
        var looks = Looks.ByPouch[pouch.Key].Where(l => IsForSale(pouch, l, s) && templates.Items.ContainsKey(l.PouchId)).ToList();
        if (looks.Count == 0)
        {
            return;
        }

        // Each way to buy is an offer of its own, the way the game does it. Every texture takes from the same stock, one for each way.
        var all = Looks.ByPouch[pouch.Key];
        var forRoubles = new StockPool($"{pouch.Key} roubles", [.. all.Select(l => (MongoId)l.OfferId)]);
        var forBarter = new StockPool($"{pouch.Key} barter", [.. all.Select(l => (MongoId)l.BarterOfferId)]);
        var level = Pouches.LevelAt(s.Trader, s.LoyaltyLevel);
        var offers = new List<Offer>();
        if (Payments.TakesRoubles(s.Payment))
        {
            offers.AddRange(looks.Select(l => new Offer(l.OfferId, l.PouchId, forRoubles, level, s.Stock, [new BarterScheme { Count = s.Price, Template = Roubles }])));
        }

        if (Payments.TakesBarter(s.Payment) && BarterCost(pouch, s) is { Count: > 0 } items)
        {
            offers.AddRange(looks.Select(l => new Offer(l.BarterOfferId, l.PouchId, forBarter, level, s.Stock, [.. items.Select(i => new BarterScheme { Count = i.Amount, Template = i.Id })])));
        }

        if (s.Trader == Pouches.Fence)
        {
            Fence.Sell(pouch.Key, offers);
            return;
        }

        if (traders.GetValueOrDefault(TraderIds[s.Trader]) is not { Assort: { } assort } trader)
        {
            logger.Error($"[Pouch Potato] {pouch.Title}: {s.Trader} was not found, so these pouches are not for sale.");
            return;
        }

        _atTraders[pouch.Key] = (trader, TraderIds[s.Trader], offers);
        Shelf.Replace(assort, OffersOf(pouch), offers, Left(TraderIds[s.Trader], offers));
        RefreshFlea(trader);
    }

    /// <summary>
    /// Makes each trader, apart from Fence, show how many pouches are left. The server writes down what players buy and
    /// clears that when the trader restocks, but it doesn't fill the shelf again. So the number left always comes from there.
    /// </summary>
    private void CountStock()
    {
        var toRefill = new Dictionary<MongoId, int>();
        foreach (var (trader, traderId, offers) in _atTraders.Values)
        {
            try
            {
                var left = Left(traderId, offers);
                var isBack = false;
                foreach (var item in trader.Assort?.Items ?? [])
                {
                    if (!left.TryGetValue(item.Id, out var count) || item.Upd is not { } details || details.StackObjectsCount == count)
                    {
                        continue;
                    }

                    // One that is being bought right now is off the shelf a moment before it is written down. So it
                    // only goes back up if the next look says the same.
                    var tooFew = details.StackObjectsCount < count;
                    if (tooFew && (!_toRefill.TryGetValue(item.Id, out var before) || before != count))
                    {
                        toRefill[item.Id] = count;
                        continue;
                    }

                    details.StackObjectsCount = count;
                    isBack |= tooFew;
                }

                if (isBack)
                {
                    RefreshFlea(trader);
                }
            }
            catch (Exception)
            {
                // The server was changing the list at the same moment. The next look gets it.
            }
        }

        _toRefill = toRefill;
    }

    // How many of each offer a trader has left. Everyone on the server shares them.
    private Dictionary<MongoId, int> Left(MongoId traderId, List<Offer> offers)
    {
        var bought = saves.GetProfiles().Values
            .Select(profile => profile.TraderPurchases?.GetValueOrDefault(traderId))
            .Where(purchases => purchases is { Count: > 0 })
            .ToList();
        return offers.ToDictionary(
            offer => offer.Id,
            offer => Math.Max(0, offer.Stock - (int)bought.Sum(purchases => offer.Pool.Offers.Sum(id => purchases!.GetValueOrDefault(id)?.PurchaseCount ?? 0))));
    }

    private static HashSet<MongoId> OffersOf(PouchType pouch) =>
        Looks.ByPouch[pouch.Key].SelectMany(l => new MongoId[] { l.OfferId, l.BarterOfferId }).ToHashSet();

    // Fence doesn't sell on pouches that players sell to him, and never has one among his random things. Otherwise they would
    // get around the stock.
    private void KeepFromFence(HashSet<MongoId> pouches)
    {
        Fence.LookAfter(pouches);
        try
        {
            traderConfig.Fence.Blacklist.UnionWith(pouches);
        }
        catch (Exception e)
        {
            logger.Error($"[Pouch Potato] Fence may have a pouch among his random things for a moment: {e.Message}");
        }
    }

    // Empty if there is nothing to swap for, or if one of the items can't be found.
    private List<(string Id, int Amount)> BarterCost(PouchType pouch, PouchSettings s)
    {
        var cost = new List<(string Id, int Amount)>();
        foreach (var (item, amount) in s.Barter.Chosen)
        {
            var id = BarterGoods.IdOf(item);
            if (templates.Items.ContainsKey(id))
            {
                cost.Add((id, amount));
                continue;
            }

            // Leaving it out would make the pouch cheaper than the player asked for.
            logger.Error($"[Pouch Potato] {pouch.Title}: {item} is not in this version of the game, so these pouches are not sold for barter items.");
            return [];
        }

        return cost;
    }

    // Takes away both offers of every look.
    private void StopSelling(PouchType pouch, string traderName)
    {
        if (traderName == Pouches.Fence)
        {
            Fence.StopSelling(pouch.Key);
        }
        else if (traders.GetValueOrDefault(TraderIds[traderName]) is { Assort: { } assort } trader)
        {
            _atTraders.Remove(pouch.Key);
            Shelf.Replace(assort, OffersOf(pouch), [], []);
            RefreshFlea(trader);
        }
    }

    // Trader offers are listed on the flea market too. This makes the server list them again.
    private static void RefreshFlea(Trader trader)
    {
        if (trader.Base is { } details)
        {
            details.RefreshTraderRagfairOffers = true;
        }
    }
}
