using CP2077SaveEditor;
using CP2077SaveEditor.Utils;
using WolvenKit.RED4.Save;
using WolvenKit.RED4.Save.Classes;
using WolvenKit.RED4.Types;

namespace CyberCAT.Cli.Commands;

public static class InventoryCommand
{
    public static int Run(Options options, List<string> args)
    {
        Func<ulong, bool> containerFilter = null;
        string search = null;
        while (args.Count > 0)
        {
            switch (args[0])
            {
                case "--container":
                    args.RemoveAt(0);
                    var name = CommandRunner.Take(args, "--container value").ToLowerInvariant();
                    containerFilter = name switch
                    {
                        "player" or "v" => (Func<ulong, bool>)(id => id == StashHelper.PlayerInventoryId),
                        // "stash" covers both the apartment stash and the car stash
                        "stash" => id => id == StashHelper.StashInventoryId || id == StashHelper.CarStashInventoryId,
                        "car-stash" => id => id == StashHelper.CarStashInventoryId,
                        _ => throw new CliException($"Unknown container '{name}'. Use player, stash or car-stash.")
                    };
                    break;
                case "--search":
                    args.RemoveAt(0);
                    search = CommandRunner.Take(args, "--search value");
                    break;
                default:
                    Cli.Fail($"Unknown argument '{args[0]}'. Usage: cp7save inventory [--container player|stash] [--search TEXT]");
                    break;
            }
        }

        var session = CommandRunner.Load(options);
        var matches = string.IsNullOrEmpty(search)
            ? ListAllItems(session.Save, containerFilter)
            : Cli.FindItems(session.Save, search, containerFilter);

        if (options.Json)
        {
            Cli.PrintJson(matches.Select(m => new
            {
                container = Cli.ContainerName(m.Container.InventoryId),
                name = Cli.ItemName(m.Item),
                tweakId = (ulong)m.Item.ItemInfo.ItemId.Id,
                quantity = m.Item.HasQuantity() ? (int)m.Item.Quantity : (int?)null,
                flags = (byte)m.Item.Flags
            }));
            return 0;
        }

        if (matches.Count == 0)
        {
            Cli.Line("No items found.");
            return 0;
        }

        Cli.Line($"{"#", 4}  {"container",-11}  {"quantity",8}  name");
        for (var i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            var quantity = match.Item.HasQuantity() ? match.Item.Quantity.ToString() : "-";
            Cli.Line($"{i + 1,4}  {Cli.ContainerName(match.Container.InventoryId),-11}  {quantity,8}  {Cli.ItemName(match.Item)}");
        }
        Cli.Line();
        Cli.Line($"{matches.Count} item(s).");
        return 0;
    }

    private static List<Cli.ItemMatch> ListAllItems(SaveFileHelper save, Func<ulong, bool> containerFilter)
    {
        var result = new List<Cli.ItemMatch>();
        foreach (var container in save.GetInventoriesContainer()?.SubInventories ?? new List<SubInventory>())
        {
            if (containerFilter != null && !containerFilter(container.InventoryId))
            {
                continue;
            }
            foreach (var item in container.Items)
            {
                result.Add(new Cli.ItemMatch(container, item));
            }
        }
        return result;
    }
}

public static class MoneyCommand
{
    public static int Run(Options options, List<string> args)
    {
        var action = CommandRunner.Take(args, "action (set, add or remove)").ToLowerInvariant();
        var amount = CommandRunner.ParseAmount(CommandRunner.Take(args, "amount"));

        return CommandRunner.Change(options, session =>
        {
            var money = Cli.FindMoney(session.Save);
            if (money == null)
            {
                Cli.Fail("No money item (Items.money) in V's inventory.");
            }
            var current = money.Quantity;
            uint updated = action switch
            {
                "set" => amount,
                "add" => ClampAdd(current, amount),
                "remove" => current >= amount ? current - amount : 0,
                _ => throw new CliException($"Unknown money action '{action}'. Use set, add or remove.")
            };
            money.Quantity = updated;
            return $"Money: {current.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} -> {updated.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}";
        });
    }

    private static uint ClampAdd(uint current, uint amount)
    {
        var sum = (ulong)current + amount;
        return sum > uint.MaxValue ? uint.MaxValue : (uint)sum;
    }
}

public static class AddItemCommand
{
    public static int Run(Options options, List<string> args)
    {
        var tweakIdText = CommandRunner.Take(args, "item TweakDBID (number or record name)");
        uint quantity = 1;
        var toStash = false;
        while (args.Count > 0)
        {
            if (args[0] == "--stash")
            {
                toStash = true;
                args.RemoveAt(0);
            }
            else
            {
                quantity = CommandRunner.ParseQuantity(CommandRunner.Take(args, "quantity"));
            }
        }

        return CommandRunner.Change(options, session =>
        {
            var id = Cli.ParseTweakId(tweakIdText);
            if (!ResourceHelper.ItemClasses.TryGetValue((ulong)id, out var record))
            {
                Cli.Fail(
                    $"Unknown item '{tweakIdText}': not in ItemClasses.json. " +
                    "Use a TweakDBID number (0x...) or a record name this build knows.");
            }

            var item = session.Save.CreateItem(id, record, quantity);

            SubInventory inventory;
            if (toStash)
            {
                inventory = StashHelper.GetOrCreateStash(session.Save, out _);
            }
            else
            {
                inventory = session.Save.GetInventory(StashHelper.PlayerInventoryId);
            }
            if (inventory == null)
            {
                Cli.Fail("The save has no inventories.");
            }

            inventory.Items.Add(item);
            return $"Added {quantity} x {Cli.ItemName(item)} ({tweakIdText}) to {(toStash ? "stash" : "player inventory")}";
        });
    }
}

public static class RemoveItemCommand
{
    public static int Run(Options options, List<string> args)
    {
        var tweakIdText = CommandRunner.Take(args, "item TweakDBID (number or record name)");
        uint? quantity = args.Count > 0 ? CommandRunner.ParseQuantity(CommandRunner.Take(args, "quantity")) : null;

        return CommandRunner.Change(options, session =>
        {
            var matches = Cli.FindItems(session.Save, tweakIdText);
            if (matches.Count == 0)
            {
                Cli.Fail($"No items matching '{tweakIdText}'.");
            }

            var match = matches[0];
            var item = match.Item;
            if (!item.HasQuantity())
            {
                match.Container.Items.Remove(item);
                return $"Removed 1 x {Cli.ItemName(item)} from {Cli.ContainerName(match.Container.InventoryId)}";
            }

            if (quantity == null)
            {
                quantity = item.Quantity;
            }

            if (quantity.Value >= item.Quantity)
            {
                match.Container.Items.Remove(item);
                return $"Removed {item.Quantity} x {Cli.ItemName(item)} from {Cli.ContainerName(match.Container.InventoryId)}";
            }

            item.Quantity -= quantity.Value;
            return $"Quantity of {Cli.ItemName(item)}: {item.Quantity + quantity.Value} -> {item.Quantity}";
        });
    }
}

public static class SetQuantityCommand
{
    public static int Run(Options options, List<string> args)
    {
        var tweakIdText = CommandRunner.Take(args, "item TweakDBID (number or record name)");
        var quantity = CommandRunner.ParseQuantity(CommandRunner.Take(args, "quantity"));

        return CommandRunner.Change(options, session =>
        {
            var matches = Cli.FindItems(session.Save, tweakIdText);
            if (matches.Count == 0)
            {
                Cli.Fail($"No items matching '{tweakIdText}'.");
            }

            var item = matches[0].Item;
            if (!item.HasQuantity())
            {
                Cli.Fail($"{Cli.ItemName(item)} has no quantity field (it is not a stackable item).");
            }

            var old = item.Quantity;
            item.Quantity = quantity;
            return $"Quantity of {Cli.ItemName(item)}: {old} -> {quantity}";
        });
    }
}

public static class MoveCommand
{
    public static int Run(Options options, List<string> args, bool toStash)
    {
        var tweakIdText = CommandRunner.Take(args, "item TweakDBID (number or record name)");

        return CommandRunner.Change(options, session =>
        {
            var playerInventory = session.Save.GetInventory(StashHelper.PlayerInventoryId);
            if (playerInventory == null)
            {
                Cli.Fail("The save has no player inventory.");
            }
            var stash = StashHelper.GetOrCreateStash(session.Save, out _);
            if (stash == null)
            {
                Cli.Fail("The save has no inventories to move items between.");
            }

            var source = toStash ? playerInventory : stash;
            var destination = toStash ? stash : playerInventory;

            var items = Cli.FindItems(session.Save, tweakIdText, id => id == source.InventoryId).Select(x => x.Item).ToList();
            if (items.Count == 0)
            {
                Cli.Fail($"No items matching '{tweakIdText}' in {(toStash ? "V's inventory" : "the stash")}.");
            }

            if (toStash)
            {
                var (moved, skipped) = StashHelper.MoveToStash(session.Save, playerInventory, stash, items);
                if (moved == 0)
                {
                    Cli.Fail($"Nothing moved: {skipped} item(s) can't go to the stash (quest items, grenades, cyberware...).");
                }
                return $"Moved {moved} item(s) to the stash ({skipped} skipped).";
            }
            else
            {
                var moved = StashHelper.MoveToInventory(source, playerInventory, items);
                if (moved == 0)
                {
                    Cli.Fail("Nothing moved.");
                }
                return $"Moved {moved} item(s) to V's inventory.";
            }
        });
    }
}
