using ElectronicsStore.Enums;

namespace ElectronicsStore.Reports;

internal enum ReportKind { Directories, Operations, DailyChart }

internal sealed class ReportExportForm : Form
{
    public ReportExportForm(StoreReports reports, ReportKind kind)
    {
        Text = kind switch
        {
            ReportKind.Directories => "Справочники — Word",
            ReportKind.Operations => "Операции и продажи — Excel",
            _ => "Продажи за день — PDF"
        };
        ClientSize = new Size(510, 228);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        var products = new CheckBox { Text = "Товары", AutoSize = true, Checked = true };
        var customers = new CheckBox { Text = "Клиенты", AutoSize = true, Checked = true };
        var from = new DateTimePicker { Format = DateTimePickerFormat.Short, Value = DateTime.Today.AddDays(-30), Width = 125 };
        var through = new DateTimePicker { Format = DateTimePickerFormat.Short, Value = DateTime.Today, Width = 125 };
        var categories = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 235, DisplayMember = nameof(CategoryChoice.Label) };
        categories.DataSource = new[] { new CategoryChoice(null, "Все категории") }
            .Concat(Enum.GetValues<ProductCategory>().Select(c => new CategoryChoice(c, StoreUi.Name(c)))).ToList();

        var fields = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill,
            WrapContents = false, Padding = new Padding(12), AutoScroll = true };
        if (kind == ReportKind.Directories)
        {
            fields.Controls.Add(new Label { Text = "Выберите справочники для выгрузки:", AutoSize = true });
            fields.Controls.Add(products);
            fields.Controls.Add(customers);
        }
        else if (kind == ReportKind.Operations)
        {
            fields.Controls.Add(Field("Начало периода:", from));
            fields.Controls.Add(Field("Конец периода:", through));
            fields.Controls.Add(Field("Категория:", categories));
            fields.Controls.Add(new Label { Text = "Обе даты входят в период. Продажи учитываются по дате доставки.", AutoSize = true });
        }
        else
        {
            fields.Controls.Add(Field("Дата доставки:", through));
            fields.Controls.Add(new Label { Text = "Диаграмма показывает число доставленных единиц по категориям.", AutoSize = true });
        }
        var save = new Button { Text = "Сохранить…", AutoSize = true };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            Height = 46, Padding = new Padding(8) };
        actions.Controls.AddRange([cancel, save]);
        Controls.Add(fields);
        Controls.Add(actions);
        AcceptButton = save;
        CancelButton = cancel;

        void ValidateSelection() => save.Enabled = kind switch
        {
            ReportKind.Directories => products.Checked || customers.Checked,
            ReportKind.Operations => from.Value.Date <= through.Value.Date,
            _ => true
        };
        products.CheckedChanged += (_, _) => ValidateSelection();
        customers.CheckedChanged += (_, _) => ValidateSelection();
        from.ValueChanged += (_, _) => ValidateSelection();
        through.ValueChanged += (_, _) => ValidateSelection();
        ValidateSelection();
        save.Click += (_, _) => StoreUi.Run(this, () =>
        {
            using var dialog = CreateSaveDialog(kind);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (!string.Equals(Path.GetExtension(dialog.FileName), "." + dialog.DefaultExt, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Укажите имя файла с расширением .{dialog.DefaultExt}.");
            UseWaitCursor = true;
            try
            {
                var end = DateOnly.FromDateTime(through.Value);
                switch (kind)
                {
                    case ReportKind.Directories:
                        reports.ExportDirectories(dialog.FileName, products.Checked, customers.Checked);
                        break;
                    case ReportKind.Operations:
                        reports.ExportOperations(dialog.FileName, DateOnly.FromDateTime(from.Value), end,
                            (categories.SelectedItem as CategoryChoice)?.Value);
                        break;
                    case ReportKind.DailyChart:
                        reports.ExportDailyPdf(dialog.FileName, end);
                        break;
                }
            }
            finally { UseWaitCursor = false; }
            MessageBox.Show(this, $"Отчёт сохранён:\n{dialog.FileName}", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            DialogResult = DialogResult.OK;
        });
    }

    private static Control Field(string title, Control input)
    {
        var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 3, 3, 6) };
        line.Controls.Add(new Label { Text = title, Width = 135, TextAlign = ContentAlignment.MiddleLeft });
        line.Controls.Add(input);
        return line;
    }

    private static SaveFileDialog CreateSaveDialog(ReportKind kind)
    {
        var (label, extension, name) = kind switch
        {
            ReportKind.Directories => ("Документ Word", "docx", "Справочники"),
            ReportKind.Operations => ("Книга Excel", "xlsx", "Операции и продажи"),
            _ => ("Документ PDF", "pdf", "Продажи по категориям")
        };
        return new SaveFileDialog { AddExtension = true, DefaultExt = extension, OverwritePrompt = true,
            Filter = $"{label} (*.{extension})|*.{extension}", FileName = $"{name}.{extension}", RestoreDirectory = true };
    }

    private sealed record CategoryChoice(ProductCategory? Value, string Label);
}
