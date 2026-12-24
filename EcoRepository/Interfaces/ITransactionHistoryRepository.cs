using EcoBO.DTO.Dashboard;
using EcoBO.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EcoRepository.Interfaces
{
    public interface ITransactionHistoryRepository
    {
        Task AddTransactionAsync(Transactionhistory transaction);
        Task UpdateTransactionAsync(Transactionhistory transaction);
        Task<Transactionhistory?> GetByOrderCodeAsync(string orderCode);
        Task<int> TryMarkAsPaidAsync(string orderCode, DateTime paidAtUtc, CancellationToken cancellationToken = default);
        Task<IEnumerable<Transactionhistory>> GetSuccessTransactionsAsync();
        Task<double> GetTotalRevenueAsync(DateTime from, DateTime to);
        Task<List<ChartDataPoint>> GetRevenueChartAsync(DateTime from, DateTime to);
    }
}
