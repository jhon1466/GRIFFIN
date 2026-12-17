using Griffin.Database.Core;
using Griffin.Database.Entities;

namespace Griffin.Database.Repositories
{
    public sealed class AccountRepository(GriffinDbContext db) : Repository<AccountEntity>(db), IAccountRepository
    {
        public AccountEntity? GetByEmail(string email)
        {
            return Db.Accounts.SingleOrDefault(a => a.Email == email);
        }

        public IReadOnlyList<uint> AllUids() => Db.Accounts.OrderBy(a => a.Uid).Select(a => a.Uid).ToList();

        public AccountEntity? GetByUid(uint uid)
        {
            return Db.Accounts.SingleOrDefault(a => a.Uid == uid);
        }
    }

    public interface IAccountRepository : IRepository<AccountEntity>
    {
        AccountEntity? GetByEmail(string email);
        AccountEntity? GetByUid(uint uid);
        IReadOnlyList<uint> AllUids();
    }
}
