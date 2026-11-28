using System.Globalization;
using ElectronicsStore.Entities;
using ElectronicsStore.Enums;
using ElectronicsStore.Repositories;
using Lab3.Builders;
using Microsoft.Extensions.Logging;

namespace ElectronicsStore.Reports;

public sealed class StoreReports(IProductRepository products, ICustomerRepository customers, IOrderRepository orders,
    ILogger<StoreReports> logger)
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public void ExportDirectories(string path, bool includeProducts, bool includeCustomers) => Export("Word: справочники", path,
        $"Товары: {includeProducts}; клиенты: {includeCustomers}", () =>
    {
        if (!includeProducts && !includeCustomers) throw new ArgumentException("Выберите хотя бы один справочник.");
        var document = new WordBuilder().AddHeading("Справочники магазина электроники")
            .AddText($"Сформировано: {DateTime.Now.ToString("g", Russian)}");
        if (includeProducts)
        {
            var rows = products.GetAll().OrderBy(p => p.Name).Select(p => new string?[]
            {
                p.Id.ToString(Russian), p.Name, StoreUi.Name(p.Category), p.Specifications,
                p.Price.ToString("N2", Russian), p.StockQuantity.ToString(Russian)
            }).ToList();
            document.AddHeading("Товары").AddText($"Записей: {rows.Count}")
                .AddTable(["№", "Модель", "Категория", "Характеристики", "Цена, руб.", "Остаток, шт."], rows, [1, 3, 2.7, 4.2, 2.4, 2.3]);
        }
        if (includeCustomers)
        {
            var rows = customers.GetAll().OrderBy(c => c.FullName).Select(c => new string?[]
                { c.Id.ToString(Russian), c.FullName, c.Phone }).ToList();
            document.AddHeading("Клиенты").AddText($"Записей: {rows.Count}")
                .AddTable(["№", "ФИО", "Телефон"], rows, [1.4, 8.7, 5.5]);
        }
        document.Save(path);
    });

    public void ExportOperations(string path, DateOnly from, DateOnly through, ProductCategory? filter) => Export("Excel: операции и продажи",
        path, $"{from:yyyy-MM-dd} – {through:yyyy-MM-dd}; категория: {Category(filter)}", () =>
    {
        var period = LocalPeriod.Create(from, through);
        var data = orders.GetAll().ToList();
        var movements = data.SelectMany(o => o.Items.Where(i => !filter.HasValue || i.Category == filter.Value)
                .Select(i => new Movement(o, i, period.Contains(o.OrderDate), period.Contains(o.ShippedAt), period.Contains(o.DeliveredAt))))
            .Where(i => i.Created || i.Shipped || i.Delivered).ToList();

        // Each operation has its own date and columns, even if the order itself was placed outside the selected period.
        var transactionRows = movements.OrderBy(m => m.Order.Id).ThenBy(m => m.Item.ProductName).Select(m => new object?[]
        {
            m.Order.Id, StoreUi.Name(m.Item.Category), m.Item.ProductName,
            m.Created ? (object)m.Order.OrderDate.ToLocalTime() : null, m.Created ? (object)m.Item.Quantity : null,
            m.Shipped ? m.Order.ShippedAt!.Value.ToLocalTime() : null, m.Shipped ? (object)m.Item.Quantity : null,
            m.Delivered ? m.Order.DeliveredAt!.Value.ToLocalTime() : null, m.Delivered ? (object)m.Item.Quantity : null,
            m.Delivered ? (object)m.Item.LineTotal : null
        });
        var workbook = new ExcelBuilder("Операции и продажи")
            .AddHeading("Операции и продажи магазина электроники")
            .AddText($"Период: {Format(from)} — {Format(through)} включительно. Категория: {Category(filter)}.")
            .AddText("Даты в местном времени. Продажа учитывается по дате доставки или выдачи заказа.")
            .AddHeading("Оформление, отправка и доставка")
            .AddTable(["Заказ", "Категория", "Модель", "Оформлен", "Оформлено, шт.", "Отправлен", "Отправлено, шт.",
                "Доставлен", "Доставлено, шт.", "Продажи, руб."], transactionRows,
                ["Итого", null, null, null, movements.Where(m => m.Created).Sum(m => (long)m.Item.Quantity), null,
                    movements.Where(m => m.Shipped).Sum(m => (long)m.Item.Quantity), null,
                    movements.Where(m => m.Delivered).Sum(m => (long)m.Item.Quantity), movements.Where(m => m.Delivered).Sum(m => m.Item.LineTotal)]);

        var sales = movements.Where(m => m.Delivered).Select(m => m.Item).ToList();
        var totalQuantity = sales.Sum(i => (long)i.Quantity);
        var totalRevenue = sales.Sum(i => i.LineTotal);
        workbook.AddHeading("Продажи по категориям").AddTable(["Категория", "Количество, шт.", "Продажи, руб."],
            sales.GroupBy(i => i.Category).OrderBy(g => StoreUi.Name(g.Key)).Select(g => new object?[]
                { StoreUi.Name(g.Key), g.Sum(i => (long)i.Quantity), g.Sum(i => i.LineTotal) }), ["Итого", totalQuantity, totalRevenue]);
        var models = sales.GroupBy(i => (i.Category, i.ProductId, i.ProductName))
            .Select(g => new { g.Key.Category, g.Key.ProductId, g.Key.ProductName, Quantity = g.Sum(i => (long)i.Quantity), Revenue = g.Sum(i => i.LineTotal) })
            .ToList();
        workbook.AddHeading("Продажи по моделям").AddTable(["Категория", "Модель", "Код товара", "Количество, шт.", "Продажи, руб."],
            models.OrderBy(m => StoreUi.Name(m.Category)).ThenBy(m => m.ProductName).Select(m => new object?[]
                { StoreUi.Name(m.Category), m.ProductName, m.ProductId, m.Quantity, m.Revenue }), ["Итого", null, null, totalQuantity, totalRevenue]);
        workbook.AddHeading("Популярные товары — 10 лидеров по количеству проданных единиц")
            .AddTable(["Место", "Модель", "Категория", "Код товара", "Продано, шт.", "Продажи, руб."],
                models.OrderByDescending(m => m.Quantity).ThenByDescending(m => m.Revenue).ThenBy(m => m.ProductName).ThenBy(m => m.ProductId)
                    .Take(10).Select((m, index) => new object?[] { index + 1, m.ProductName, StoreUi.Name(m.Category), m.ProductId, m.Quantity, m.Revenue }));

        var incomplete = data.Where(o => period.Contains(o.OrderDate) && o.Status != OrderStatus.Delivered)
            .Select(o => new { Order = o, Lines = o.Items.Where(i => !filter.HasValue || i.Category == filter.Value).ToList() })
            .Where(o => o.Lines.Count > 0).OrderBy(o => o.Order.OrderDate).ThenBy(o => o.Order.Id).ToList();
        workbook.AddHeading("Невыполненные заказы, оформленные за период")
            .AddText("Статус указан на момент выгрузки; при выборе категории показаны только подходящие позиции.")
            .AddTable(["Заказ", "Дата оформления", "Клиент", "Доставка", "Статус", "Товаров, шт.", "Сумма, руб."],
                incomplete.Select(o => new object?[] { o.Order.Id, o.Order.OrderDate.ToLocalTime(), o.Order.CustomerName,
                    StoreUi.Name(o.Order.Delivery), StoreUi.Name(o.Order.Status), o.Lines.Sum(i => (long)i.Quantity), o.Lines.Sum(i => i.LineTotal) }),
                ["Итого", null, null, null, null, incomplete.Sum(o => o.Lines.Sum(i => (long)i.Quantity)), incomplete.Sum(o => o.Lines.Sum(i => i.LineTotal))]);
        workbook.Save(path);
    });

    public void ExportDailyPdf(string path, DateOnly date) => Export("PDF: продажи по категориям", path, $"Дата: {date:yyyy-MM-dd}", () =>
    {
        var period = LocalPeriod.Create(date, date);
        var slices = orders.GetAll().Where(o => period.Contains(o.DeliveredAt)).SelectMany(o => o.Items)
            .GroupBy(i => i.Category).Select(g => (Label: StoreUi.Name(g.Key), Value: g.Sum(i => (long)i.Quantity)))
            .OrderByDescending(g => g.Value).ThenBy(g => g.Label).ToList();
        var document = new PdfBuilder().AddHeading("Продажи по категориям товаров")
            .AddText($"Дата доставки или выдачи: {Format(date)}. Всего продано: {slices.Sum(i => i.Value)} шт.");
        if (slices.Count > 0)
            document.AddPieChart(slices.Select(i => (i.Label, (double)i.Value)), "Распределение по количеству проданных товаров");
        else
            document.AddText("За выбранную дату доставленных заказов нет.");
        document.Save(path);
    });

    private void Export(string report, string path, string parameters, Action write)
    {
        try
        {
            logger.LogInformation("Формирование отчёта {Report}: {Parameters}", report, parameters);
            write();
            logger.LogInformation("Отчёт {Report} сохранён: {FileName}", report, Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Не удалось сформировать отчёт {Report}: {Parameters}", report, parameters);
            throw;
        }
    }

    private static string Category(ProductCategory? category) => category is { } value ? StoreUi.Name(value) : "Все категории";
    private static string Format(DateOnly date) => date.ToString("dd.MM.yyyy", Russian);

    private sealed record Movement(Order Order, OrderItem Item, bool Created, bool Shipped, bool Delivered);

    private readonly record struct LocalPeriod(DateTime StartUtc, DateTime EndUtc)
    {
        public static LocalPeriod Create(DateOnly from, DateOnly through)
        {
            if (from > through) throw new ArgumentException("Начальная дата не может быть позже конечной.");
            if (through == DateOnly.MaxValue) throw new ArgumentException("Конечная дата выходит за допустимый диапазон.");
            return new LocalPeriod(from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime(),
                through.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime());
        }

        public bool Contains(DateTime? time) => time is { } date && date >= StartUtc && date < EndUtc;
    }
}
