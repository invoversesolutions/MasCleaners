using MasCleaners.DataConnection;
using MasCleaners.Interfaces;
using MasCleaners.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
namespace MasCleaners.Repositories
{
    public class UnitOfWork : IUnitOfWork
    {
        private IDbContextTransaction? _transaction;
        public readonly SqlDbContext _dbContext;

        public IServiceCategory ServiceCategory { get; private set; }
       
        public IServiceOptions ServiceOptions { get; private set; }
        public ICart Cart { get; private set; }
        public ICartItem CartItem { get; private set; }

        public ICustomerRepository Customer { get; private set; }
        public IBookingRepository Booking { get; private set; }
        public IBookingItemRepository BookingItem { get; private set; }

        public ICustomerAddress CustomerAddress { get; private set; }

        public IEmployee Employee { get; private set; }

        public IPayment Payment { get; private set; }
        public IVatSetting VatSetting { get; private set; }
        public IInvoice Invoice { get; private set; }
        public IInvoiceItem InvoiceItem { get; private set; }
        public IBookingRescheduleRequest BookingRescheduleRequest { get; private set; }

        public IPayFastTransaction PayFastTransaction { get; private set; }
        public IPaystackTransaction PaystackTransaction { get; private set; }


        public UnitOfWork(SqlDbContext dbContext)
        {
            _dbContext = dbContext;
            ServiceCategory = new ServiceCategoryRepository(_dbContext);
            ServiceOptions = new ServiceOptionsRepository(_dbContext);
            Cart = new CartRepository(_dbContext);
            CartItem = new CartItemRepository(_dbContext);
            Customer = new CustomerRepository(_dbContext);
            Booking = new BookingRepository(_dbContext);
            BookingItem = new BookingItemRepository(_dbContext);
            CustomerAddress = new CustomerAddressRepository(_dbContext);
            Employee = new EmployeeRepository(_dbContext);
            Payment = new PayementRepository(_dbContext);
            VatSetting = new VatSettingRepository(_dbContext);
            Invoice = new InvoiceRepository(_dbContext);
            InvoiceItem = new InvoiceItemRepository(_dbContext);
            BookingRescheduleRequest = new BookingRescheduleRequestRepository(_dbContext);
            PayFastTransaction = new PayFastTransactionRepository(_dbContext);
            PaystackTransaction = new PaystackTransactionRepository(_dbContext);
        }
        Task IUnitOfWork.CommitAsync() => _dbContext.SaveChangesAsync();
       

      

            public async Task BeginTransactionAsync()
            {
                _transaction = await _dbContext.Database.BeginTransactionAsync();
            }

            public async Task CommitTransactionAsync()
            {
                if (_transaction == null)
                    return;

                await _transaction.CommitAsync();
                await _transaction.DisposeAsync();
                _transaction = null;
            }

            public async Task RollbackTransactionAsync()
            {
                if (_transaction == null)
                    return;

                await _transaction.RollbackAsync();
                await _transaction.DisposeAsync();
                _transaction = null;
            }
     }
}
