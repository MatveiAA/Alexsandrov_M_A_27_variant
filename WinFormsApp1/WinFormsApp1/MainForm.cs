using ElectronicsStore.Reports;
using Microsoft.Extensions.DependencyInjection;

namespace ElectronicsStore;

public partial class MainForm : Form
{
    private readonly IServiceProvider? _services;

    public MainForm()
    {
        InitializeComponent();
        Text = "Магазин электроники";
        StartPosition = FormStartPosition.CenterScreen;
        var menu = new MenuStrip();
        var directories = new ToolStripMenuItem("Справочники");
        directories.DropDownItems.Add("Товары", null, (_, _) => ShowForm<ProductListForm>());
        directories.DropDownItems.Add("Клиенты", null, (_, _) => ShowForm<CustomerListForm>());
        var operations = new ToolStripMenuItem("Операции");
        operations.DropDownItems.Add("Заказы", null, (_, _) => ShowForm<OrderListForm>());
        var reports = new ToolStripMenuItem("Отчёты");
        reports.DropDownItems.Add("Справочники → Word", null, (_, _) => ShowReport(ReportKind.Directories));
        reports.DropDownItems.Add("Операции и продажи → Excel", null, (_, _) => ShowReport(ReportKind.Operations));
        reports.DropDownItems.Add("Продажи за день → PDF", null, (_, _) => ShowReport(ReportKind.DailyChart));
        menu.Items.AddRange([directories, operations, reports]);
        MainMenuStrip = menu;
        Controls.Add(menu);
    }

    public MainForm(IServiceProvider services) : this() => _services = services;

    private void ShowReport(ReportKind kind)
    {
        if (_services is null) return;
        StoreUi.Run(this, () =>
        {
            using var form = new ReportExportForm(_services.GetRequiredService<StoreReports>(), kind);
            form.ShowDialog(this);
        });
    }

    private void ShowForm<T>() where T : Form
    {
        if (_services is null) return;
        StoreUi.Run(this, () =>
        {
            // ActivatorUtilities does not retain disposed modal forms in the root container.
            using var form = ActivatorUtilities.CreateInstance<T>(_services);
            form.ShowDialog(this);
        });
    }
}
