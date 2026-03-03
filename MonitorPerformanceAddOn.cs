using System;
using System.Windows;
using NinjaTrader.Gui.Tools;
using NinjaTrader.NinjaScript;

namespace NinjaTrader.NinjaScript.AddOns
{
    public class MonitorPerformanceAddOn : AddOnBase
    {
        private NTMenuItem menuItem;
        private MonitorPerformanceWindow janela;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name        = "Monitor de Performance";
                Description = "Exibe metricas de performance de trading em tempo real";
            }
            else if (State == State.Terminated)
            {
                if (menuItem != null)
                    menuItem.Click -= OnMenuClick;
            }
        }

        protected override void OnWindowCreated(Window window)
        {
            var cc = window as NinjaTrader.Gui.ControlCenter;
            if (cc == null) return;

            NTMenuItem menuNew = null;
            if (cc.MainMenu != null)
            {
                foreach (object item in cc.MainMenu)
                {
                    if (item is NTMenuItem mi && mi.Header.ToString() == "New")
                    {
                        menuNew = mi;
                        break;
                    }
                }
            }

            if (menuNew != null)
            {
                // Evita duplicar o item de menu a cada recompilacao ou abertura de janela
                foreach (object existing in menuNew.Items)
                {
                    if (existing is NTMenuItem emi &&
                        emi.Header != null &&
                        emi.Header.ToString() == "Monitor de Performance")
                        return;
                }

                menuItem = new NTMenuItem { Header = "Monitor de Performance" };
                menuItem.Click += OnMenuClick;
                menuNew.Items.Add(menuItem);
            }
        }

        private void OnMenuClick(object sender, RoutedEventArgs e)
        {
            if (janela == null)
            {
                janela = new MonitorPerformanceWindow();
                janela.Closed += (s, args) => janela = null;
            }
            janela.Show();
            janela.Activate();
        }
    }
}
