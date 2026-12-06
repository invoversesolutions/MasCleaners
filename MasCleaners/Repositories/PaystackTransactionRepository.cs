using MasCleaners.DataConnection;
using MasCleaners.Interfaces;
using MasCleaners.Models;

namespace MasCleaners.Repositories
{
    public class PaystackTransactionRepository : Repository<PaystackTransaction>, IPaystackTransaction
    {
        public PaystackTransactionRepository(SqlDbContext context) : base(context)
        {
        }
    }
}
