using Griffin.Database.Core;
using Griffin.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Griffin.Database.Repositories
{
    public sealed class ItemRepository(GriffinDbContext db) : Repository<ItemEntity>(db), IItemRepository
    {
        public ItemEntity[] GetItemsByUid(uint uid)
        {
            return Db.Items.Where(i => i.Account.Uid == uid).ToArray();
        }

        public ItemEntity[] GetItemsByUidAndType(uint uid, int type)
        {
            return Db.Items.Where(i => i.Account.Uid == uid && i.Type == type).ToArray();
        }

        public ItemEntity? GetByItemId(uint uid, uint itemId)
        {
            // Check EF Local cache first so unsaved adds/modifications in this scope are always visible
            // without triggering lazy loading of the entire account.Items collection.
            foreach (ItemEntity local in Db.Items.Local)
            {
                if (local.ItemId != itemId)
                    continue;
                var entry = Db.Entry(local);
                if (entry.State == EntityState.Deleted)
                    continue;
                if ((entry.Property("AccountUid").CurrentValue is uint fk && fk == uid)
                    || (entry.Reference(i => i.Account).IsLoaded && local.Account?.Uid == uid))
                    return local;
            }

            return Db.Items.SingleOrDefault(i => i.Account.Uid == uid && i.ItemId == itemId);
        }
    }

    public interface IItemRepository : IRepository<ItemEntity>
    {
        ItemEntity? GetByItemId(uint uid, uint itemId);
        ItemEntity[] GetItemsByUid(uint uid);
        ItemEntity[] GetItemsByUidAndType(uint uid, int type);
    }
}
