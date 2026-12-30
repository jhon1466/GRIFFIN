using Google.Protobuf.Collections;
using Griffin.Common.Proto;
using Griffin.Database.Entities;
using Griffin.Database.Repositories;
using Griffin.Database.Services;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Per-account balances of resource items (currencies, stamina...). In the client tables the items of type 1 are the
    /// resources and <c>Resource.resource_ex</c> is indexed by item id. Balances live in <see cref="ItemEntity"/> rows with
    /// <c>Type == 1</c>, so no migration is needed. Spending is all-or-nothing and returns the
    /// <see cref="SC_ResourceUpdate"/> the client needs to refresh its counters.
    /// </summary>
    public interface IResourceService : IGameService
    {
        int GetBalance(uint accountUid, uint itemId);

        /// <summary>Gives the account the starting balance of every listed resource it does not have a row for yet.</summary>
        void SeedMissing(uint accountUid, IEnumerable<KeyValuePair<uint, int>> startingBalances);

        /// <summary>Overwrites the balances in an <c>SC_Resource</c> with the persisted ones.</summary>
        void ApplyTo(uint accountUid, Resource resource);

        bool CanAfford(uint accountUid, IReadOnlyDictionary<uint, int> cost);

        /// <summary>Deducts <paramref name="cost"/> atomically; false (and nothing changes) when any balance is short.</summary>
        bool TrySpend(uint accountUid, IReadOnlyDictionary<uint, int> cost, out SC_ResourceUpdate update);

        SC_ResourceUpdate Add(uint accountUid, IReadOnlyDictionary<uint, int> gains);
    }

    public sealed class ResourceService(IItemRepository itemRepository, IAccountService accountService, IServiceProvider? services = null) : IResourceService
    {
        public const int ResourceItemType = 1;
        private const uint PaidCreditToken = 10;
        private const uint FreeCreditToken = 11;

        internal static Dictionary<uint, int> PurchaseCost(IResourceService balances, uint uid, uint currency, int amount)
        {
            if (currency != FreeCreditToken)
                return new() { [currency] = amount };

            // The client shows both Credit Token balances together and spends free tokens first.
            int free = Math.Clamp(balances.GetBalance(uid, FreeCreditToken), 0, amount);
            int paid = amount - free;
            Dictionary<uint, int> cost = [];
            if (free > 0 || amount == 0)
                cost[FreeCreditToken] = free;
            if (paid > 0)
                cost[PaidCreditToken] = paid;
            return cost;
        }

        public int GetBalance(uint accountUid, uint itemId)
        {
            ItemEntity? row = itemRepository.GetByItemId(accountUid, itemId);
            return row is { Type: ResourceItemType } ? row.Count : 0;
        }

        /// <summary>
        /// Serializes seeding: the account entity is shared (cached) by every connection of the account, so two logins of a brand-new
        /// account at the same moment would both see "no row" and both add it, which breaks the unique index (AccountUid, ItemId).
        /// </summary>
        private static readonly object SeedLock = new();

        public void SeedMissing(uint accountUid, IEnumerable<KeyValuePair<uint, int>> startingBalances)
        {
            lock (SeedLock)
                SeedMissingLocked(accountUid, startingBalances);
        }

        private void SeedMissingLocked(uint accountUid, IEnumerable<KeyValuePair<uint, int>> startingBalances)
        {
            AccountEntity account = Account(accountUid);
            int seeded = 0;

            foreach ((uint itemId, int amount) in startingBalances)
            {
                if (itemId == 0 || amount <= 0)
                    continue;

                // a resource the account already has a row for keeps its balance (spending can legitimately leave it at 0)
                if (account.Items.Any(i => i.ItemId == itemId && i.Type == ResourceItemType))
                    continue;

                // an old "give every item" command may have created the row with another type; reuse it
                ItemEntity? existing = account.Items.FirstOrDefault(i => i.ItemId == itemId);
                if (existing is null)
                    account.Items.Add(new ItemEntity { ItemId = itemId, Type = ResourceItemType, Count = amount });
                else
                {
                    existing.Type = ResourceItemType;
                    existing.Count = amount;
                }

                seeded++;
            }

            if (seeded == 0)
                return;

            itemRepository.SaveChanges();
            Log.Information("Seeded {Count} starting resource balance(s) for account {Uid}.", seeded, accountUid);
        }

        public void ApplyTo(uint accountUid, Resource resource)
        {
            RepeatedField<int> values = resource.ResourceEx;
            foreach (ItemEntity row in Rows(accountUid))
            {
                while (values.Count <= row.ItemId)
                    values.Add(0);

                values[(int)row.ItemId] = row.Count;
            }
        }

        public bool CanAfford(uint accountUid, IReadOnlyDictionary<uint, int> cost)
        {
            foreach ((uint itemId, int amount) in cost)
            {
                if (amount < 0)
                    return false;
                if (amount == 0)
                    continue;

                ItemEntity? row = itemRepository.GetByItemId(accountUid, itemId);
                int have = row is { Type: ResourceItemType } ? row.Count : 0;
                if (have < amount)
                    return false;
            }

            return true;
        }

        public bool TrySpend(uint accountUid, IReadOnlyDictionary<uint, int> cost, out SC_ResourceUpdate update)
        {
            update = new SC_ResourceUpdate();
            var resolved = new List<(uint ItemId, int Amount, ItemEntity Row)>(cost.Count);

            foreach ((uint itemId, int amount) in cost)
            {
                if (amount < 0)
                    return false;
                if (amount == 0)
                    continue;

                ItemEntity? row = itemRepository.GetByItemId(accountUid, itemId);
                if (row is not { Type: ResourceItemType } || row.Count < amount)
                    return false;

                resolved.Add((itemId, amount, row));
            }

            foreach ((uint itemId, int amount, ItemEntity row) in resolved)
            {
                row.Count -= amount;
                update.ResourceEx[itemId] = row.Count;
            }

            if (resolved.Count > 0)
                itemRepository.SaveChanges();
            // R-103: gold (萨狄斯金, item 2) spent is condition class 2 link 4002, which battle pass and event tasks ask for
            if (services is not null && cost.GetValueOrDefault(2u) is > 0 and int gold)
                DeferredConditions.Add(services, accountUid, 2, "4002", (uint)gold);
            return true;
        }

        public SC_ResourceUpdate Add(uint accountUid, IReadOnlyDictionary<uint, int> gains)
        {
            SC_ResourceUpdate update = new();
            AccountEntity? account = null;
            bool changed = false;

            foreach ((uint itemId, int amount) in gains)
            {
                if (itemId == 0 || amount <= 0)
                    continue;

                // Look up by ItemId regardless of Type so a pre-existing row with a stale Type is promoted
                // instead of failing the (AccountUid, ItemId) unique index.
                ItemEntity? row = itemRepository.GetByItemId(accountUid, itemId);
                if (row is null)
                {
                    account ??= Account(accountUid);
                    row = new ItemEntity { Account = account, ItemId = itemId, Type = ResourceItemType, Count = 0 };
                    itemRepository.Add(row);
                }
                else if (row.Type != ResourceItemType)
                {
                    row.Type = ResourceItemType;
                }

                row.Count = (int)Math.Min((long)row.Count + amount, int.MaxValue);
                update.ResourceEx[itemId] = row.Count;
                changed = true;
            }

            if (changed)
                itemRepository.SaveChanges();
            return update;
        }

        private AccountEntity Account(uint accountUid) =>
            accountService.GetByUid(accountUid)
            ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");

        private IEnumerable<ItemEntity> Rows(uint accountUid) =>
            itemRepository.GetItemsByUidAndType(accountUid, ResourceItemType);
    }
}
