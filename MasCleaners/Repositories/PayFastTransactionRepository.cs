using MasCleaners.DataConnection;
using MasCleaners.Interfaces;
using MasCleaners.Models;

namespace MasCleaners.Repositories
{
    public class PayFastTransactionRepository : Repository<PayFastTransaction>, IPayFastTransaction
    {
        public PayFastTransactionRepository(SqlDbContext context) : base(context)
        {
        }
    }
}
