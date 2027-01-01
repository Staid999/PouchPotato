using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace PouchPotato;

/// <summary>The offers that share one stock: every texture of a type of pouch, for roubles or for barter items.</summary>
internal sealed record StockPool(string Name, MongoId[] Offers);

/// <summary>One way to buy one pouch. Stock is how many its pool has after a restock.</summary>
internal sealed record Offer(MongoId Id, MongoId Pouch, StockPool Pool, int Level, int Stock, List<BarterScheme> Cost);

/// <summary>Puts pouches on a trader's shelf.</summary>
internal static class Shelf
{
    /// <summary>
    /// Takes things off a shelf, with anything inside them, and puts these offers on it. The lists are replaced rather than
    /// edited, because the server may be sending them to a player. Sold out offers stay there, with none left.
    /// </summary>
    public static void Replace(TraderAssort shelf, HashSet<MongoId> takeOff, List<Offer> offers, Dictionary<MongoId, int> left, bool isFence = false)
    {
        var items = shelf.Items.ToList();
        var gone = takeOff.Select(id => id.ToString()).ToHashSet();
        while (items.RemoveAll(item => gone.Contains(item.Id.ToString()) || (item.ParentId is { } parent && gone.Contains(parent) && gone.Add(item.Id.ToString()))) > 0)
        {
            // Once more, for what was inside those.
        }

        items.AddRange(offers.Select(offer => new Item
        {
            Id = offer.Id,
            Template = offer.Pouch,
            ParentId = "hideout",
            SlotId = "hideout",

            // The limit is what makes the server write down who bought how many. For Fence it doesn't, so what was bought is filled in here.
            Upd = new Upd
            {
                StackObjectsCount = left[offer.Id],
                BuyRestrictionMax = offer.Stock,
                BuyRestrictionCurrent = isFence ? offer.Stock - left[offer.Id] : 0,
            },
        }));

        var prices = shelf.BarterScheme.Where(price => !takeOff.Contains(price.Key)).ToDictionary(price => price.Key, price => price.Value);
        var levels = shelf.LoyalLevelItems.Where(level => !takeOff.Contains(level.Key)).ToDictionary(level => level.Key, level => level.Value);
        foreach (var offer in offers)
        {
            // Copies, because the server can change the prices in Fence's stock.
            prices[offer.Id] = [[.. offer.Cost.Select(cost => cost with { })]];
            levels[offer.Id] = offer.Level;
        }

        // An offer without a price would be an error, a price without an offer is not. So prices are the first to be added.
        shelf.LoyalLevelItems = levels;
        shelf.BarterScheme = prices;
        shelf.Items = items;
    }
}
