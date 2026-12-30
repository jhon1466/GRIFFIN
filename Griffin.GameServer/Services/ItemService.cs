using Griffin.Database.Entities;
using Griffin.Database.Repositories;
using Griffin.Database.Services;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    public sealed class ItemService(
        IItemRepository itemRepository,
        IAccountService accountService,
        ITableService tableService) : IItemService
    {
        private const int DefaultItemCount = 999;

        public void AddAllItems(uint accountUid)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            List<ItemData> itemData = tableService.GetTable<ItemData>();
            var existingItemIds = new HashSet<uint>(account.Items.Select(i => i.ItemId));

            var newItems = itemData
                .Where(d => d.Id != 0 && !existingItemIds.Contains(d.Id))
                .Select(d => new ItemEntity
                {
                    ItemId = d.Id,
                    Type = d.Type,
                    Count = DefaultItemCount,
                })
                .ToList();

            account.AddItems(newItems);
            itemRepository.SaveChanges();
        }

        public ItemEntity[] GetPlayerItems(uint accountUid)
        {
            return itemRepository.GetItemsByUid(accountUid);
        }

        public void AddItem(uint accountUid, ItemEntity item)
        {
            ItemEntity? existing = itemRepository.GetByItemId(accountUid, item.ItemId);
            if (existing is not null)
            {
                existing.Count = (int)Math.Min((long)existing.Count + item.Count, int.MaxValue);
                if (existing.Type == 0 && item.Type != 0)
                    existing.Type = item.Type;
            }
            else
            {
                var account = accountService.GetByUid(accountUid)
                    ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
                item.Account = account;
                itemRepository.Add(item);
            }
            itemRepository.SaveChanges();
        }

        public int GetBalance(uint accountUid, uint itemId) =>
            itemRepository.GetByItemId(accountUid, itemId)?.Count ?? 0;

        public bool CanAfford(uint accountUid, IReadOnlyDictionary<uint, int> cost)
        {
            foreach ((uint itemId, int amount) in cost)
            {
                if (amount < 0)
                    return false;
                if (amount == 0)
                    continue;
                ItemEntity? row = itemRepository.GetByItemId(accountUid, itemId);
                if (row is null || row.Count < amount)
                    return false;
            }
            return true;
        }

        public void Grant(uint accountUid, uint itemId, int type, int amount)
        {
            ItemEntity? existing = itemRepository.GetByItemId(accountUid, itemId);
            if (existing is null)
            {
                var account = accountService.GetByUid(accountUid)
                    ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
                itemRepository.Add(new ItemEntity { Account = account, ItemId = itemId, Type = type, Count = amount });
            }
            else
            {
                existing.Count = (int)Math.Min((long)existing.Count + amount, int.MaxValue);
            }

            itemRepository.SaveChanges();
        }

        public bool TrySpend(uint accountUid, IReadOnlyDictionary<uint, int> cost, out Common.Proto.SC_Items update)
        {
            update = new Common.Proto.SC_Items();
            var resolved = new List<(uint ItemId, int Amount, ItemEntity Row)>(cost.Count);

            foreach ((uint itemId, int amount) in cost)
            {
                if (amount < 0)
                    return false;
                if (amount == 0)
                    continue;

                ItemEntity? row = itemRepository.GetByItemId(accountUid, itemId);
                if (row is null || row.Count < amount)
                    return false;

                resolved.Add((itemId, amount, row));
            }

            foreach ((uint itemId, int amount, ItemEntity row) in resolved)
            {
                row.Count -= amount;
                update.Items[itemId] = row.Count;
            }

            if (resolved.Count > 0)
                itemRepository.SaveChanges();
            return true;
        }

        public bool RemoveItem(uint accountUid, ItemEntity item)
        {
            ItemEntity? existing = itemRepository.GetByItemId(accountUid, item.ItemId);
            if (existing is null)
                return false;

            itemRepository.Remove(existing);
            itemRepository.SaveChanges();
            return true;
        }
    }

    public interface IItemService : IGameService
    {
        ItemEntity[] GetPlayerItems(uint accountUid);
        int GetBalance(uint accountUid, uint itemId);
        bool CanAfford(uint accountUid, IReadOnlyDictionary<uint, int> cost);
        void AddItem(uint accountUid, ItemEntity item);
        bool RemoveItem(uint accountUid, ItemEntity item);
        void AddAllItems(uint accountUid);

        /// <summary>Adds <paramref name="amount"/> to the stack of <paramref name="itemId"/> (creating it when missing).</summary>
        void Grant(uint accountUid, uint itemId, int type, int amount);

        /// <summary>Takes <paramref name="cost"/> from the item stacks all-or-nothing; the update carries the new counts.</summary>
        bool TrySpend(uint accountUid, IReadOnlyDictionary<uint, int> cost, out Common.Proto.SC_Items update);
    }
}
