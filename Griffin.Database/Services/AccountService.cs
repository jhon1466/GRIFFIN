using Griffin.Database.Entities;
using Griffin.Database.Repositories;

namespace Griffin.Database.Services
{
    public interface IAccountService
    {
        AccountEntity? GetByUid(uint accountUid);
        AccountEntity? GetByEmail(string email);
        AccountEntity CreateAccount(string email, string passwordHash, bool isGuest, DateTime nowUtc);
        void UpdateLastLogin(AccountEntity account, DateTime nowUtc);
        /// <summary>Every account uid, oldest first.</summary>
        IReadOnlyList<uint> AllUids();
    }

    public sealed class AccountService(IAccountRepository accountRepository) : IAccountService
    {
        public AccountEntity? GetByUid(uint accountUid)
        {
            return accountRepository.GetByUid(accountUid);
        }

        public IReadOnlyList<uint> AllUids() => accountRepository.AllUids();

        public AccountEntity? GetByEmail(string email)
        {
            return accountRepository.GetByEmail(email);
        }

        public AccountEntity CreateAccount(string email, string passwordHash, bool isGuest, DateTime nowUtc)
        {
            var account = new AccountEntity
            {
                Email = email,
                PasswordHash = passwordHash,
                IsGuest = isGuest,
                TimeCreated = nowUtc,
                TimeLastLogin = nowUtc,
                BackgroundId = 1001,
            };

            accountRepository.Add(account);
            accountRepository.SaveChanges();
            return account;
        }

        public void UpdateLastLogin(AccountEntity account, DateTime nowUtc)
        {
            account.TimeLastLogin = nowUtc;
            accountRepository.SaveChanges();
        }
    }
}
