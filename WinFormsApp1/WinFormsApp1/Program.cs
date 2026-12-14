using System;
using System.Windows.Forms;
using ElectronicsStore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace ElectronicsStore
{
    internal static class Program
    {
        public static IServiceProvider ServiceProvider { get; private set; }

        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();

            ServiceProvider = DependencyContainer.Configure();

            Application.Run(new MainForm());
        }
    }
}