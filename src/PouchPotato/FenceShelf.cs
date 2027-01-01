using System.Text.Json;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Services.Commerce;

namespace PouchPotato;

/// <summary>
/// The pouches that Fence sells. Every few minutes the server gives him all new things, with a new time on his card. It also
/// takes what is sold out off his shelf, and keeps no record of what players bought. So for the pouches this does all of that:
/// they stay on the shelf, and are restocked when the time on his card runs out, like at the other traders.
/// </summary>
internal sealed class FenceShelf(FenceService fence, string file, Action<string> problem)
{
    /// <summary>What was bought since the last restock, by stock pool, and when the next restock is. Times are in Unix seconds.</summary>
    private sealed record Sales(double RestockAt, Dictionary<string, int> Sold);

    private const double Day = 24 * 60 * 60;
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    // Every offer this mod can make. Any other offer of a pouch is one that someone sold to him.
    private static readonly HashSet<MongoId> OurOffers =
        Looks.ByPouch.Values.SelectMany(looks => looks).SelectMany(look => new MongoId[] { look.OfferId, look.BarterOfferId }).ToHashSet();

    private readonly Dictionary<string, List<Offer>> _offers = [];
    private HashSet<MongoId> _pouches = [];
    private Sales _sales = Read(file);
    private bool _changed;

    // His stock at the last look, the time the server gave it, what else was in it, and how many each pouch offer had left.
    private TraderAssort? _stock;
    private double _serverTime;
    private List<MongoId> _others = [];
    private readonly Dictionary<MongoId, int> _had = [];

    /// <summary>The pouches this mod looks after. He only ever has them in the offers given here.</summary>
    public void LookAfter(IEnumerable<MongoId> pouches) => _pouches = [.. pouches];

    /// <summary>Sells these for one type of pouch, instead of what he had for it.</summary>
    public void Sell(string pouch, List<Offer> offers)
    {
        _offers[pouch] = offers;
        _changed = true;
        Update();
    }

    /// <summary>Stops selling one type of pouch.</summary>
    public void StopSelling(string pouch)
    {
        _changed |= _offers.Remove(pouch);
        Update();
    }

    /// <summary>Counts what was bought, and puts everything back the way it should be. Done many times a second.</summary>
    public void Update()
    {
        try
        {
            // He has no stock yet while the server is starting.
            if (fence.GetMainFenceAssort() is { } stock)
            {
                Update(stock);
            }
        }
        catch (Exception)
        {
            // The server was changing his stock at the same moment. The next look gets it.
        }
    }

    private void Update(TraderAssort stock)
    {
        var before = _sales;
        if (ReferenceEquals(stock, _stock))
        {
            CountSales(stock);
        }
        else
        {
            _stock = stock;
            _serverTime = stock.NextResupply ?? 0;
            _had.Clear();
            _changed = true;
        }

        List<Offer> offers = [.. _offers.Values.SelectMany(o => o)];
        if (offers.Count > 0)
        {
            var now = (double)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (_sales.RestockAt <= now || _sales.RestockAt > now + Day)
            {
                _sales = new Sales(_serverTime > now ? _serverTime : now + (60 * 60), []);
                _changed = true;
            }

            stock.NextResupply = _sales.RestockAt; // The time on his card.
        }

        var strangers = stock.Items.Where(item => _pouches.Contains(item.Template) && !OurOffers.Contains(item.Id)).Select(item => item.Id).ToList();
        if (_changed || strangers.Count > 0 || offers.Any(offer => !stock.BarterScheme.ContainsKey(offer.Id)))
        {
            var left = offers.ToDictionary(offer => offer.Id, offer => Math.Max(0, offer.Stock - _sales.Sold.GetValueOrDefault(offer.Pool.Name)));
            Shelf.Replace(stock, [.. OurOffers, .. strangers], offers, left, isFence: true);
            _had.Clear();
            foreach (var (offer, count) in left)
            {
                _had[offer] = count;
            }

            _changed = false;
        }

        _others = [.. stock.BarterScheme.Keys.Where(id => !OurOffers.Contains(id))];
        if (!ReferenceEquals(before, _sales))
        {
            Write();
        }
    }

    private void CountSales(TraderAssort stock)
    {
        // The server can take random things off his shelf, as if other players had bought them. Those lose their price as well,
        // which things that a real player buys don't. Nothing is counted then, so the pouches go back the way they were.
        if (_others.Any(id => !stock.BarterScheme.ContainsKey(id)))
        {
            _changed = true;
            return;
        }

        var has = stock.Items.Where(item => _had.ContainsKey(item.Id)).ToDictionary(item => item.Id, item => (int)(item.Upd?.StackObjectsCount ?? 0));
        foreach (var offer in _offers.Values.SelectMany(o => o))
        {
            var bought = _had.GetValueOrDefault(offer.Id) - has.GetValueOrDefault(offer.Id);
            if (bought > 0 && stock.BarterScheme.ContainsKey(offer.Id))
            {
                _sales = _sales with { Sold = new(_sales.Sold) { [offer.Pool.Name] = _sales.Sold.GetValueOrDefault(offer.Pool.Name) + bought } };
                _had[offer.Id] -= bought;
                _changed = true;
            }
        }
    }

    // Kept in a file, so that restarting the server isn't a restock.
    private static Sales Read(string file)
    {
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Sales>(File.ReadAllText(file)) is { Sold: not null } sales)
            {
                return sales;
            }
        }
        catch (Exception)
        {
            // Damaged. He starts with a full stock.
        }

        return new Sales(0, []);
    }

    private void Write()
    {
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(_sales, Format));
        }
        catch (Exception e)
        {
            problem($"Could not save what was bought from Fence, so he may restock when the server restarts: {e.Message}");
        }
    }
}
