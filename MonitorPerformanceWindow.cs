using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using NinjaTrader.Cbi;
using NinjaTrader.Gui.Tools;

namespace NinjaTrader.NinjaScript.AddOns
{
    public class ValorMonetarioColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null) return Brushes.White;
            
            decimal valorDecimal = 0;
            if (value is decimal d)
                valorDecimal = d;
            else if (value is double db)
                valorDecimal = (decimal)db;
            else if (value is int i)
                valorDecimal = i;
            
            if (valorDecimal > 0)
                return Brushes.LimeGreen;
            else if (valorDecimal < 0)
                return Brushes.Red;
            else
                return Brushes.White;
        }
        
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
    
    public class MonitorPerformanceWindow : NTWindow, INotifyPropertyChanged
    {
        private TabControl tabControl;
        private ComboBox contaComboBox;
        private ComboBox periodoComboBox;
        private DatePicker dataInicioDatePicker;
        private DatePicker dataFimDatePicker;
        private Canvas graficoCanvas;
        private DispatcherTimer timerAtualizacao;

        // Crosshair interativo do gráfico
        private List<(double xCanvas, double yCanvas, decimal patrimonio, TradeInfo trade)> _graficoPontos;
        private System.Windows.Shapes.Line _crosshairV;
        private System.Windows.Shapes.Line _crosshairH;
        private Border _tooltipGrafico;
        private TextBlock _tooltipTexto;
        
        private ObservableCollection<TradeInfo> _todasOperacoes;
        private ObservableCollection<TradeInfo> _operacoesFiltradas;
        private PerformanceMetrics _metricas;
        private string _contaSelecionada;
        private string _periodoSelecionado;
        
        private string _arquivoHistorico;
        private string _dbPath;
        private HashSet<string> _tradesProcessados;
        private HashSet<string> _executionsVistas;

        public MonitorPerformanceWindow()
        {
            Title = "Monitor de Performance NinjaTrader";
            Width = 1200;
            Height = 700;
            Background = new SolidColorBrush(Color.FromRgb(43, 43, 43));
            
            TodasOperacoes = new ObservableCollection<TradeInfo>();
            OperacoesFiltradas = new ObservableCollection<TradeInfo>();
            _tradesProcessados = new HashSet<string>();
            _executionsVistas = new HashSet<string>();
            
            string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string ninjaTraderPath = System.IO.Path.Combine(documentsPath, "NinjaTrader 8", "db", "MonitorPerformance");
            if (!System.IO.Directory.Exists(ninjaTraderPath))
                System.IO.Directory.CreateDirectory(ninjaTraderPath);
            _arquivoHistorico = System.IO.Path.Combine(ninjaTraderPath, "trades_historico.csv");
            _dbPath = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "NinjaTrader 8", "db", "NinjaTrader.sqlite");

            ContaSelecionada = "Todas as Contas";
            PeriodoSelecionado = "Dia";
            
            InitializeComponent();
            
            if (!System.IO.File.Exists(_arquivoHistorico))
            {
                ImportarHistoricoInicial();
            }
            
            CarregarHistorico();
            CarregarHistoricoSQLite();
            CarregarDadosNinjaTrader();

            IniciarMonitoramentoTempoReal();
        }

        public ObservableCollection<TradeInfo> TodasOperacoes
        {
            get => _todasOperacoes;
            set
            {
                _todasOperacoes = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<TradeInfo> OperacoesFiltradas
        {
            get => _operacoesFiltradas;
            set
            {
                _operacoesFiltradas = value;
                OnPropertyChanged();
            }
        }

        public PerformanceMetrics Metricas
        {
            get => _metricas;
            set
            {
                _metricas = value;
                OnPropertyChanged();
            }
        }

        public string ContaSelecionada
        {
            get => _contaSelecionada;
            set
            {
                _contaSelecionada = value;
                OnPropertyChanged();
                AplicarFiltros();
            }
        }

        public string PeriodoSelecionado
        {
            get => _periodoSelecionado;
            set
            {
                _periodoSelecionado = value;
                OnPropertyChanged();
                AplicarFiltros();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private void IniciarMonitoramentoTempoReal()
        {
            timerAtualizacao = new DispatcherTimer();
            timerAtualizacao.Interval = TimeSpan.FromSeconds(2);
            timerAtualizacao.Tick += (s, e) => AtualizarDadosTempoReal();
            timerAtualizacao.Start();
        }

        private void AtualizarDadosTempoReal()
        {
            bool dadosNovos = false;

            foreach (var account in Account.All)
            {
                if (account.Connection == null || account.Connection.Status != ConnectionStatus.Connected)
                    continue;

                // Verifica se hí execuções novas que ainda não foram vistas
                bool temExecucoesNovas = false;
                foreach (var exec in account.Executions)
                {
                    string execId = exec.ExecutionId;
                    if (!_executionsVistas.Contains(execId))
                    {
                        temExecucoesNovas = true;
                        break;
                    }
                }

                if (!temExecucoesNovas)
                    continue;

                // Registra todas as execuções atuais como vistas
                foreach (var exec in account.Executions)
                    _executionsVistas.Add(exec.ExecutionId);

                // Reprocessa todas as execuções para reconstruir os trades completos
                var trades = ProcessarExecucoes(account.Executions, account.Name);

                foreach (var trade in trades)
                {
                    string chave = $"{trade.Instrumento}_{trade.DataAbertura:yyyyMMddHHmmss}_{trade.DataFechamento:yyyyMMddHHmmss}_{trade.Conta}";

                    if (!_tradesProcessados.Contains(chave))
                    {
                        TodasOperacoes.Add(trade);
                        _tradesProcessados.Add(chave);
                        SalvarTrade(trade);
                        dadosNovos = true;
                    }
                }
            }

            if (dadosNovos)
                AplicarFiltros();
        }

        private void InitializeComponent()
        {
            var mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            
            var filtrosPanel = CriarPainelFiltros();
            Grid.SetRow(filtrosPanel, 0);
            mainGrid.Children.Add(filtrosPanel);
            
            tabControl = new TabControl
            {
                Background = new SolidColorBrush(Color.FromRgb(43, 43, 43)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(64, 64, 64)),
                Margin = new Thickness(10)
            };
            
            var abaResumo = new TabItem { Header = "Resumo" };
            abaResumo.Content = CriarAbaResumo();
            tabControl.Items.Add(abaResumo);
            
            var abaOperacoes = new TabItem { Header = "Operações" };
            abaOperacoes.Content = CriarAbaOperacoes();
            tabControl.Items.Add(abaOperacoes);
            
            var abaGraficos = new TabItem { Header = "Gráficos" };
            abaGraficos.Content = CriarAbaGraficos();
            tabControl.Items.Add(abaGraficos);
            
            Grid.SetRow(tabControl, 1);
            mainGrid.Children.Add(tabControl);
            
            Content = mainGrid;
        }

        private StackPanel CriarPainelFiltros()
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Background = new SolidColorBrush(Color.FromRgb(35, 35, 35)),
                Margin = new Thickness(10, 10, 10, 0),
                Height = 50
            };
            
            var contaPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(10, 0, 20, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            
            var contaLabel = new TextBlock
            {
                Text = "Conta:",
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            
            contaComboBox = new ComboBox
            {
                Width = 200,
                Background = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(92, 92, 92))
            };
            
            contaComboBox.Items.Add("Todas as Contas");
            foreach (var account in Account.All)
            {
                if (account.Connection != null && account.Connection.Status == ConnectionStatus.Connected)
                {
                    contaComboBox.Items.Add(account.Name);
                }
            }
            contaComboBox.SelectedIndex = 0;
            contaComboBox.SelectionChanged += (s, e) =>
            {
                if (contaComboBox.SelectedItem != null)
                    ContaSelecionada = contaComboBox.SelectedItem.ToString();
            };
            
            contaPanel.Children.Add(contaLabel);
            contaPanel.Children.Add(contaComboBox);
            panel.Children.Add(contaPanel);
            
            var periodoPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 20, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            
            var periodoLabel = new TextBlock
            {
                Text = "Período:",
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            
            periodoComboBox = new ComboBox
            {
                Width = 150,
                Background = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(92, 92, 92))
            };
            
            periodoComboBox.Items.Add("Dia");
            periodoComboBox.Items.Add("Semanal");
            periodoComboBox.Items.Add("Mensal");
            periodoComboBox.Items.Add("Últimos 30 dias");
            periodoComboBox.Items.Add("Intervalo de Datas");
            periodoComboBox.SelectedIndex = 0;
            periodoComboBox.SelectionChanged += (s, e) =>
            {
                if (periodoComboBox.SelectedItem != null)
                {
                    PeriodoSelecionado = periodoComboBox.SelectedItem.ToString();
                    
                    if (PeriodoSelecionado == "Intervalo de Datas")
                    {
                        if (dataInicioDatePicker != null) dataInicioDatePicker.Visibility = Visibility.Visible;
                        if (dataFimDatePicker != null) dataFimDatePicker.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        if (dataInicioDatePicker != null) dataInicioDatePicker.Visibility = Visibility.Collapsed;
                        if (dataFimDatePicker != null) dataFimDatePicker.Visibility = Visibility.Collapsed;
                    }
                }
            };
            
            periodoPanel.Children.Add(periodoLabel);
            periodoPanel.Children.Add(periodoComboBox);
            panel.Children.Add(periodoPanel);
            
            dataInicioDatePicker = new DatePicker
            {
                Width = 120,
                SelectedDate = DateTime.Today,
                Visibility = Visibility.Collapsed,
                Background = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(92, 92, 92)),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            dataInicioDatePicker.SelectedDateChanged += (s, e) => AplicarFiltros();
            panel.Children.Add(dataInicioDatePicker);
            
            dataFimDatePicker = new DatePicker
            {
                Width = 120,
                SelectedDate = DateTime.Today,
                Visibility = Visibility.Collapsed,
                Background = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(92, 92, 92)),
                VerticalAlignment = VerticalAlignment.Center
            };
            dataFimDatePicker.SelectedDateChanged += (s, e) => AplicarFiltros();
            panel.Children.Add(dataFimDatePicker);
            
            return panel;
        }        private ScrollViewer CriarAbaResumo()
        {
            var scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromRgb(43, 43, 43))
            };
            
            var mainGrid = new Grid { Margin = new Thickness(20) };
            for (int i = 0; i < 9; i++)
                mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            
            var titulo = new TextBlock
            {
                Text = "Resumo de Performance",
                Foreground = Brushes.White,
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 20)
            };
            Grid.SetRow(titulo, 0);
            mainGrid.Children.Add(titulo);
            
            var secao1 = new Grid { Margin = new Thickness(0, 0, 0, 20) };
            secao1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secao1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            
            var colunaEsq = CriarColunaMetricas(new[]
            {
                ("Saldo Líquido Total", "ResultadoLiqTotal", "R$ {0:N2}", true),
                ("Lucro Bruto", "LucroBruto", "R$ {0:N2}", true),
                ("Fator de Lucro", "FatorLucro", "{0:N2}", false)
            });
            Grid.SetColumn(colunaEsq, 0);
            secao1.Children.Add(colunaEsq);
            
            var colunaDir = CriarColunaMetricas(new[]
            {
                ("Saldo Total", "ResultadoTotal", "R$ {0:N2}", true),
                ("Prejuízo Bruto", "PrejuizoBruto", "R$ {0:N2}", true),
                ("Custos", "Custos", "R$ {0:N2}", true)
            });
            Grid.SetColumn(colunaDir, 1);
            secao1.Children.Add(colunaDir);
            
            Grid.SetRow(secao1, 1);
            mainGrid.Children.Add(secao1);
            
            var tituloOp = new TextBlock
            {
                Text = "Operações",
                Foreground = Brushes.White,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 10, 0, 10)
            };
            Grid.SetRow(tituloOp, 2);
            mainGrid.Children.Add(tituloOp);
            
            var secao2 = new Grid { Margin = new Thickness(0, 0, 0, 20) };
            secao2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secao2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            
            var colunaEsq2 = CriarColunaMetricas(new[]
            {
                ("Número Total de Operações", "NumeroTotalOperacoes", "{0}", false),
                ("Operações Vencedoras", "OperacoesVencedoras", "{0}", false),
                ("Operações Zeradas", "OperacoesZeradas", "{0}", false)
            });
            Grid.SetColumn(colunaEsq2, 0);
            secao2.Children.Add(colunaEsq2);
            
            var colunaDir2 = CriarColunaMetricas(new[]
            {
                ("Percentual de Operações Vencedoras", "PercentualVencedoras", "{0:N2}%", false),
                ("Operações Perdedoras", "OperacoesPerdedoras", "{0}", false),
                ("", "", "", false)
            });
            Grid.SetColumn(colunaDir2, 1);
            secao2.Children.Add(colunaDir2);
            
            Grid.SetRow(secao2, 3);
            mainGrid.Children.Add(secao2);
            
            var secao3 = new Grid { Margin = new Thickness(0, 0, 0, 20) };
            secao3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secao3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            
            var colunaEsq3 = CriarColunaMetricas(new[]
            {
                ("Média de Lucro/Prejuízo", "MediaLucroPrejuizo", "R$ {0:N2}", true),
                ("Média de Operações Vencedoras", "MediaOperacoesVencedoras", "R$ {0:N2}", true),
                ("Maior Operação Vencedora", "MaiorOperacaoVencedora", "R$ {0:N2}", true),
                ("Maior Sequência Vencedora", "MaiorSequenciaVencedora", "{0}", false),
                ("Média de Tempo em Op. Vencedoras", "MediaTempoOpVencedoras", "{0:hh\\:mm\\:ss}", false),
                ("Tempo Médio de Operação Total", "TempoMedioOperacaoTotal", "{0:hh\\:mm\\:ss}", false)
            });
            Grid.SetColumn(colunaEsq3, 0);
            secao3.Children.Add(colunaEsq3);
            
            var colunaDir3 = CriarColunaMetricas(new[]
            {
                ("Razão Média Lucro:Média Prejuízo", "RazaoMediaLucroMediaPrejuizo", "{0:N2}", false),
                ("Média de Operações Perdedoras", "MediaOperacoesPerdedoras", "R$ {0:N2}", true),
                ("Maior Operação Perdedora", "MaiorOperacaoPerdedora", "R$ {0:N2}", true),
                ("Maior Sequência Perdedora", "MaiorSequenciaPerdedora", "{0}", false),
                ("Média de Tempo em Op. Perdedoras", "MediaTempoOpPerdedoras", "{0:hh\\:mm\\:ss}", false),
                ("Percentual de Tempo no Mercado", "PercentualTempoMercado", "{0:N2}%", false)
            });
            Grid.SetColumn(colunaDir3, 1);
            secao3.Children.Add(colunaDir3);
            
            Grid.SetRow(secao3, 4);
            mainGrid.Children.Add(secao3);
            
            var secao4 = new Grid { Margin = new Thickness(0, 0, 0, 20) };
            secao4.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secao4.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            
            var colunaEsq4 = CriarColunaMetricas(new[]
            {
                ("Máximo Ações/Contratos", "MaximoAcoesContratos", "{0}", false),
                ("Retorno no Capital Inicial", "RetornoCapitalInicial", "{0:N2}%", false),
                ("Patrimônio Máximo", "PatrimonioMaximo", "R$ {0:N2}", true)
            });
            Grid.SetColumn(colunaEsq4, 0);
            secao4.Children.Add(colunaEsq4);
            
            Grid.SetRow(secao4, 5);
            mainGrid.Children.Add(secao4);
            
            var tituloDrawdown = new TextBlock
            {
                Text = "Declínio Máximo (Topo ao Fundo)",
                Foreground = Brushes.White,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 10, 0, 10)
            };
            Grid.SetRow(tituloDrawdown, 6);
            mainGrid.Children.Add(tituloDrawdown);
            
            var secao5 = new Grid { Margin = new Thickness(0, 0, 0, 20) };
            secao5.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secao5.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            
            var colunaEsq5 = CriarColunaMetricas(new[]
            {
                ("Valor", "DeclinioMaximoTopoFundo", "R$ {0:N2}", true),
                ("Drawdown como % do Saldo Total", "DrawdownPercTopoFundo", "{0:N2}%", false)
            });
            Grid.SetColumn(colunaEsq5, 0);
            secao5.Children.Add(colunaEsq5);
            
            Grid.SetRow(secao5, 7);
            mainGrid.Children.Add(secao5);
            
            var tituloDrawdownTrade = new TextBlock
            {
                Text = "Declínio Máximo (Trade a Trade)",
                Foreground = Brushes.White,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 10, 0, 10)
            };
            Grid.SetRow(tituloDrawdownTrade, 8);
            mainGrid.Children.Add(tituloDrawdownTrade);
            
            var secao6 = new Grid { Margin = new Thickness(0, 0, 0, 20) };
            secao6.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secao6.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            
            var colunaEsq6 = CriarColunaMetricas(new[]
            {
                ("Valor", "DeclinioMaximoTradeATrade", "R$ {0:N2}", true),
                ("Drawdown como % do Saldo Total", "DrawdownPercTradeATrade", "{0:N2}%", false)
            });
            Grid.SetColumn(colunaEsq6, 0);
            secao6.Children.Add(colunaEsq6);
            
            Grid.SetRow(secao6, 9);
            mainGrid.Children.Add(secao6);
            
            scrollViewer.Content = mainGrid;
            return scrollViewer;
        }

        private StackPanel CriarColunaMetricas((string titulo, string propriedade, string formato, bool colorir)[] metricas)
        {
            var stackPanel = new StackPanel { Margin = new Thickness(5) };
            
            foreach (var metrica in metricas)
            {
                if (string.IsNullOrEmpty(metrica.titulo))
                {
                    stackPanel.Children.Add(new Border { Height = 60 });
                    continue;
                }
                
                var border = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(35, 35, 35)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(64, 64, 64)),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 0, 10),
                    Padding = new Thickness(15, 10, 15, 10)
                };
                
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                
                var tituloText = new TextBlock
                {
                    Text = metrica.titulo,
                    Foreground = new SolidColorBrush(Color.FromRgb(180, 180, 180)),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(tituloText, 0);
                
                var valorText = new TextBlock
                {
                    Foreground = Brushes.White,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                
                var binding = new Binding($"Metricas.{metrica.propriedade}")
                {
                    Source = this,
                    StringFormat = metrica.formato
                };
                valorText.SetBinding(TextBlock.TextProperty, binding);
                
                if (metrica.colorir)
                {
                    var colorBinding = new Binding($"Metricas.{metrica.propriedade}")
                    {
                        Source = this,
                        Converter = new ValorMonetarioColorConverter()
                    };
                    valorText.SetBinding(TextBlock.ForegroundProperty, colorBinding);
                }
                
                Grid.SetColumn(valorText, 1);
                
                grid.Children.Add(tituloText);
                grid.Children.Add(valorText);
                border.Child = grid;
                stackPanel.Children.Add(border);
            }
            
            return stackPanel;
        }
        private DataGrid CriarAbaOperacoes()
        {
            var dataGrid = new DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                IsReadOnly = true,
                Background = new SolidColorBrush(Color.FromRgb(43, 43, 43)),
                RowBackground = new SolidColorBrush(Color.FromRgb(30, 30, 30)),
                AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(37, 37, 37)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(64, 64, 64)),
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(64, 64, 64)),
                HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Single,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                Margin = new Thickness(10),
                Foreground = Brushes.White,
                FontSize = 13
            };
            
            var headerStyle = new Style(typeof(DataGridColumnHeader));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.BackgroundProperty, new SolidColorBrush(Color.FromRgb(25, 25, 25))));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.ForegroundProperty, Brushes.White));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.FontWeightProperty, FontWeights.Bold));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.PaddingProperty, new Thickness(8)));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(80, 80, 80))));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
            dataGrid.ColumnHeaderStyle = headerStyle;
            
            var cellStyle = new Style(typeof(DataGridCell));
            cellStyle.Setters.Add(new Setter(DataGridCell.ForegroundProperty, Brushes.White));
            cellStyle.Setters.Add(new Setter(DataGridCell.BackgroundProperty, Brushes.Transparent));
            cellStyle.Setters.Add(new Setter(DataGridCell.BorderBrushProperty, Brushes.Transparent));
            cellStyle.Setters.Add(new Setter(DataGridCell.PaddingProperty, new Thickness(8, 4, 8, 4)));
            dataGrid.CellStyle = cellStyle;
            
            var rowStyle = new Style(typeof(DataGridRow));
            rowStyle.Setters.Add(new Setter(DataGridRow.ForegroundProperty, Brushes.White));
            dataGrid.RowStyle = rowStyle;
            
            dataGrid.Columns.Add(new DataGridTextColumn 
            { 
                Header = "Instrumento", 
                Binding = new Binding("Instrumento"),
                Width = 100
            });
            
            dataGrid.Columns.Add(new DataGridTextColumn 
            { 
                Header = "Abertura", 
                Binding = new Binding("DataAbertura") { StringFormat = "dd/MM/yyyy HH:mm" },
                Width = 140
            });
            
            dataGrid.Columns.Add(new DataGridTextColumn 
            { 
                Header = "Fechamento", 
                Binding = new Binding("DataFechamento") { StringFormat = "dd/MM/yyyy HH:mm" },
                Width = 140
            });
            
            dataGrid.Columns.Add(new DataGridTextColumn 
            { 
                Header = "Qtd", 
                Binding = new Binding("Quantidade"),
                Width = 60
            });
            
            dataGrid.Columns.Add(new DataGridTextColumn 
            { 
                Header = "Direção", 
                Binding = new Binding("Direcao"),
                Width = 80
            });
            
            dataGrid.Columns.Add(new DataGridTextColumn 
            { 
                Header = "Resultado", 
                Binding = new Binding("LucroLiquido") { StringFormat = "R$ {0:N2}" },
                Width = 120
            });
            
            dataGrid.SetBinding(DataGrid.ItemsSourceProperty, new Binding("OperacoesFiltradas") { Source = this });
            
            return dataGrid;
        }

        private ScrollViewer CriarAbaGraficos()
        {
            var scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromRgb(43, 43, 43))
            };
            
            var grid = new Grid { Margin = new Thickness(20) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            
            var titulo = new TextBlock
            {
                Text = "Gráfico de Patrimônio",
                Foreground = Brushes.White,
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 20)
            };
            Grid.SetRow(titulo, 0);
            grid.Children.Add(titulo);
            
            graficoCanvas = new Canvas
            {
                Background = new SolidColorBrush(Color.FromRgb(35, 35, 35)),
                MinHeight = 400,
                Cursor = System.Windows.Input.Cursors.Cross
            };
            graficoCanvas.SizeChanged += (s, e) =>
            {
                if (graficoCanvas.ActualWidth > 0)
                    DesenharGraficoPatrimonio(graficoCanvas);
            };

            // Criar elementos de overlay do crosshair (adicionados ao canvas uma única vez)
            _crosshairV = new System.Windows.Shapes.Line
            {
                Stroke = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _crosshairH = new System.Windows.Shapes.Line
            {
                Stroke = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _tooltipTexto = new TextBlock
            {
                Foreground = Brushes.White,
                FontSize = 13,
                Padding = new Thickness(6, 4, 6, 4)
            };
            _tooltipGrafico = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(220, 30, 30, 30)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(200, 100, 100, 100)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Child = _tooltipTexto,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            Panel.SetZIndex(_tooltipGrafico, 100);
            graficoCanvas.Children.Add(_crosshairV);
            graficoCanvas.Children.Add(_crosshairH);
            graficoCanvas.Children.Add(_tooltipGrafico);

            graficoCanvas.MouseMove  += GraficoCanvas_MouseMove;
            graficoCanvas.MouseLeave += GraficoCanvas_MouseLeave;

            Grid.SetRow(graficoCanvas, 1);
            grid.Children.Add(graficoCanvas);

            scrollViewer.Content = grid;
            return scrollViewer;
        }

        private void DesenharGraficoPatrimonio(Canvas canvas)
        {
            canvas.Children.Clear();

            if (OperacoesFiltradas == null || OperacoesFiltradas.Count == 0)
                return;

            var trades = OperacoesFiltradas.OrderBy(t => t.DataFechamento).ToList();
            var pontos = new List<(double x, double y, decimal patrimonio)>();

            decimal patrimonioAcumulado = 0;
            for (int i = 0; i < trades.Count; i++)
            {
                patrimonioAcumulado += trades[i].LucroLiquido;
                pontos.Add((i, (double)patrimonioAcumulado, patrimonioAcumulado));
            }

            if (pontos.Count == 0) return;

            double width  = canvas.ActualWidth;
            double height = canvas.ActualHeight;
            double marginTop   = 40;
            double marginLeft  = 70;   // espaço para labels Y á esquerda
            double marginRight = 20;
            double marginBottom = 55;  // espaço extra para labels X abaixo

            double maxPatrimonio = pontos.Max(p => p.y);
            double minPatrimonio = pontos.Min(p => p.y);
            double range = maxPatrimonio - minPatrimonio;
            if (range == 0) range = 1;

            // Divisor seguro para o índice X (evita divisão por zero com 1 único ponto)
            double divisorX = Math.Max(1, pontos.Count - 1);

            // Funções de coordenada
            Func<double, double> toX = idx =>
                marginLeft + (idx / divisorX) * (width - marginLeft - marginRight);
            Func<double, double> toY = val =>
                height - marginBottom - ((val - minPatrimonio) / range) * (height - marginTop - marginBottom);

            // --- Linha horizontal do eixo X ---
            var eixoX = new System.Windows.Shapes.Line
            {
                X1 = marginLeft, Y1 = height - marginBottom,
                X2 = width - marginRight, Y2 = height - marginBottom,
                Stroke = Brushes.DimGray, StrokeThickness = 1
            };
            canvas.Children.Add(eixoX);

            // --- Linha zero (se patrimônio vai negativo) ---
            if (minPatrimonio < 0 && maxPatrimonio > 0)
            {
                double zeroY = toY(0);
                var linhaZero = new System.Windows.Shapes.Line
                {
                    X1 = marginLeft, Y1 = zeroY,
                    X2 = width - marginRight, Y2 = zeroY,
                    Stroke = Brushes.Gray, StrokeThickness = 1,
                    StrokeDashArray = new DoubleCollection { 5, 3 }
                };
                canvas.Children.Add(linhaZero);
            }

            // --- Sombra + Linha do patrimônio ---
            // yZero: coordenada Y do valor 0 (clampada dentro da área útil)
            double yZero = Math.Min(height - marginBottom, Math.Max(marginTop, toY(0)));

            var brushSombraVerde    = new SolidColorBrush(Color.FromArgb(60,   0, 200,   0));
            var brushSombraVermelha = new SolidColorBrush(Color.FromArgb(60, 200,   0,   0));
            brushSombraVerde.Freeze();
            brushSombraVermelha.Freeze();

            for (int i = 0; i < pontos.Count - 1; i++)
            {
                double x1 = toX(pontos[i].x);
                double y1 = toY(pontos[i].y);
                double x2 = toX(pontos[i + 1].x);
                double y2 = toY(pontos[i + 1].y);

                double v1 = pontos[i].y;
                double v2 = pontos[i + 1].y;

                if ((v1 >= 0 && v2 >= 0) || (v1 <= 0 && v2 <= 0))
                {
                    // Segmento não cruza zero → trapézio simples
                    var sombra = new System.Windows.Shapes.Polygon
                    {
                        Points = new PointCollection(new[]
                        {
                            new System.Windows.Point(x1, y1),
                            new System.Windows.Point(x2, y2),
                            new System.Windows.Point(x2, yZero),
                            new System.Windows.Point(x1, yZero)
                        }),
                        Fill   = (v1 >= 0) ? brushSombraVerde : brushSombraVermelha,
                        Stroke = null
                    };
                    canvas.Children.Add(sombra);
                }
                else
                {
                    // Segmento cruza zero → dois trióngulos
                    // Proporção t onde o valor cruza 0: v1 + t*(v2-v1) = 0 → t = -v1/(v2-v1) = v1/(v1-v2)
                    double t      = v1 / (v1 - v2);
                    double xCross = x1 + t * (x2 - x1);

                    // Trióngulo do lado positivo (v1>=0 → lado esquerdo; v2>=0 → lado direito)
                    double xP = v1 >= 0 ? x1 : x2;
                    double yP = v1 >= 0 ? y1 : y2;
                    var triVerde = new System.Windows.Shapes.Polygon
                    {
                        Points = new PointCollection(new[]
                        {
                            new System.Windows.Point(xP, yP),
                            new System.Windows.Point(xCross, yZero),
                            new System.Windows.Point(xP, yZero)
                        }),
                        Fill   = brushSombraVerde,
                        Stroke = null
                    };

                    // Trióngulo do lado negativo
                    double xN = v1 < 0 ? x1 : x2;
                    double yN = v1 < 0 ? y1 : y2;
                    var triVermelho = new System.Windows.Shapes.Polygon
                    {
                        Points = new PointCollection(new[]
                        {
                            new System.Windows.Point(xN, yN),
                            new System.Windows.Point(xCross, yZero),
                            new System.Windows.Point(xN, yZero)
                        }),
                        Fill   = brushSombraVermelha,
                        Stroke = null
                    };

                    canvas.Children.Add(triVerde);
                    canvas.Children.Add(triVermelho);
                }

                // Linha do segmento (por cima da sombra)
                var linha = new System.Windows.Shapes.Line
                {
                    X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                    Stroke = Brushes.LimeGreen,
                    StrokeThickness = 2
                };
                canvas.Children.Add(linha);
            }

            // Ponto isolado (apenas 1 trade)
            if (pontos.Count == 1)
            {
                double cx = toX(0);
                double cy = toY(pontos[0].y);
                var ponto = new System.Windows.Shapes.Ellipse
                {
                    Width = 6, Height = 6,
                    Fill = Brushes.LimeGreen
                };
                Canvas.SetLeft(ponto, cx - 3);
                Canvas.SetTop(ponto, cy - 3);
                canvas.Children.Add(ponto);
            }

            // --- Labels do eixo Y (máx e mín) ---
            var labelMax = new TextBlock
            {
                Text = $"R$ {maxPatrimonio:N2}",
                Foreground = Brushes.White,
                FontSize = 13,
                TextAlignment = TextAlignment.Right,
                Width = marginLeft - 5
            };
            Canvas.SetLeft(labelMax, 0);
            Canvas.SetTop(labelMax, toY(maxPatrimonio) - 8);
            canvas.Children.Add(labelMax);

            var labelMin = new TextBlock
            {
                Text = $"R$ {minPatrimonio:N2}",
                Foreground = Brushes.White,
                FontSize = 13,
                TextAlignment = TextAlignment.Right,
                Width = marginLeft - 5
            };
            Canvas.SetLeft(labelMin, 0);
            Canvas.SetTop(labelMin, toY(minPatrimonio) - 8);
            canvas.Children.Add(labelMin);

            // --- Labels do eixo X (data/hora) ---
            // Determinar se o período abrange mais de 1 dia
            bool multiDia = (trades[trades.Count - 1].DataFechamento - trades[0].DataFechamento).TotalDays >= 1.0;

            // Selecionar até 6 índices igualmente espaçados (sempre incluir primeiro e último)
            int passo = Math.Max(1, (int)Math.Round(pontos.Count / 6.0));
            var indicesLabel = new System.Collections.Generic.HashSet<int>();
            for (int i = 0; i < pontos.Count; i += passo)
                indicesLabel.Add(i);
            indicesLabel.Add(pontos.Count - 1);

            foreach (int idx in indicesLabel.OrderBy(v => v))
            {
                double xPos = toX(idx);
                DateTime dataLabel = trades[idx].DataFechamento;

                // Tick vertical abaixo da linha X
                var tick = new System.Windows.Shapes.Line
                {
                    X1 = xPos, Y1 = height - marginBottom,
                    X2 = xPos, Y2 = height - marginBottom + 5,
                    Stroke = Brushes.Gray, StrokeThickness = 1
                };
                canvas.Children.Add(tick);

                // Texto do label
                string texto = multiDia
                    ? dataLabel.ToString("dd/MM") + "\n" + dataLabel.ToString("HH:mm")
                    : dataLabel.ToString("HH:mm");

                var label = new TextBlock
                {
                    Text = texto,
                    Foreground = Brushes.Gray,
                    FontSize = 12,
                    TextAlignment = TextAlignment.Center,
                    Width = 55   // largura fixa para centralizar com Canvas.SetLeft
                };
                Canvas.SetLeft(label, xPos - 27);
                Canvas.SetTop(label, height - marginBottom + 7);
                canvas.Children.Add(label);
            }

            // Salvar pontos calculados para consulta interativa do crosshair
            _graficoPontos = trades.Select((t, i) => (
                xCanvas:    toX(i),
                yCanvas:    toY(pontos[i].y),
                patrimonio: pontos[i].patrimonio,
                trade:      t
            )).ToList();

            // Manter overlays do crosshair sempre no topo após o redraw do canvas
            if (_crosshairV != null)
            {
                canvas.Children.Remove(_crosshairV);
                canvas.Children.Remove(_crosshairH);
                canvas.Children.Remove(_tooltipGrafico);
                canvas.Children.Add(_crosshairV);
                canvas.Children.Add(_crosshairH);
                canvas.Children.Add(_tooltipGrafico);
            }
        }

        private void GraficoCanvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_graficoPontos == null || _graficoPontos.Count == 0) return;

            var pos = e.GetPosition(graficoCanvas);
            double w = graficoCanvas.ActualWidth;
            double h = graficoCanvas.ActualHeight;

            const double marginLeft   = 70;
            const double marginRight  = 20;
            const double marginTop    = 40;
            const double marginBottom = 55;

            // Fora da área útil do gráfico → ocultar crosshair
            if (pos.X < marginLeft || pos.X > w - marginRight ||
                pos.Y < marginTop  || pos.Y > h - marginBottom)
            {
                _crosshairV.Visibility    = Visibility.Collapsed;
                _crosshairH.Visibility    = Visibility.Collapsed;
                _tooltipGrafico.Visibility = Visibility.Collapsed;
                return;
            }

            // Ponto mais próximo horizontalmente
            var nearest = _graficoPontos
                .OrderBy(p => Math.Abs(p.xCanvas - pos.X))
                .First();
            double distX = Math.Abs(nearest.xCanvas - pos.X);

            // Linha vertical: snapa ao ponto se próximo, senão segue o mouse
            double snapX = distX <= 20 ? nearest.xCanvas : pos.X;
            _crosshairV.X1 = snapX; _crosshairV.Y1 = marginTop;
            _crosshairV.X2 = snapX; _crosshairV.Y2 = h - marginBottom;
            _crosshairV.Visibility = Visibility.Visible;

            if (distX <= 20)
            {
                // Snap á linha: mostrar crosshair horizontal e tooltip
                _crosshairH.X1 = marginLeft;      _crosshairH.Y1 = nearest.yCanvas;
                _crosshairH.X2 = w - marginRight; _crosshairH.Y2 = nearest.yCanvas;
                _crosshairH.Visibility = Visibility.Visible;

                bool multiDia = (_graficoPontos.Last().trade.DataFechamento -
                                 _graficoPontos.First().trade.DataFechamento).TotalDays >= 1.0;
                string dataStr  = multiDia
                    ? nearest.trade.DataFechamento.ToString("dd/MM/yy HH:mm")
                    : nearest.trade.DataFechamento.ToString("HH:mm:ss");
                string valorStr = nearest.patrimonio >= 0
                    ? $"R$ +{nearest.patrimonio:N2}"
                    : $"R$ {nearest.patrimonio:N2}";

                _tooltipTexto.Text = $"{dataStr}\n{valorStr}";
                _tooltipGrafico.Visibility = Visibility.Visible;

                // Posicionar tooltip: á direita e acima do ponto; ajustar se sair dos limites
                _tooltipGrafico.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double tw = _tooltipGrafico.DesiredSize.Width;
                double th = _tooltipGrafico.DesiredSize.Height;
                double tx = nearest.xCanvas + 12;
                double ty = nearest.yCanvas - th - 6;
                if (tx + tw > w - marginRight) tx = nearest.xCanvas - tw - 12;
                if (ty < marginTop)            ty = nearest.yCanvas + 10;
                Canvas.SetLeft(_tooltipGrafico, tx);
                Canvas.SetTop(_tooltipGrafico,  ty);
            }
            else
            {
                _crosshairH.Visibility    = Visibility.Collapsed;
                _tooltipGrafico.Visibility = Visibility.Collapsed;
            }
        }

        private void GraficoCanvas_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_crosshairV     != null) _crosshairV.Visibility    = Visibility.Collapsed;
            if (_crosshairH     != null) _crosshairH.Visibility    = Visibility.Collapsed;
            if (_tooltipGrafico != null) _tooltipGrafico.Visibility = Visibility.Collapsed;
        }

        private void ImportarHistoricoInicial()
        {
            try
            {
                string caminhoCSV = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), 
                    "Downloads", 
                    "Erros Compilacao", 
                    "execucoes.csv");
                
                if (System.IO.File.Exists(caminhoCSV))
                {
                    ImportarExecucoesCSV(caminhoCSV);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Erro ao importar histórico: {ex.Message}");
            }
        }

        private void ImportarExecucoesCSV(string caminhoArquivo)
        {
            try
            {
                var linhas = System.IO.File.ReadAllLines(caminhoArquivo);
                if (linhas.Length <= 1) return;
                
                var execucoesPorConta = new Dictionary<string, List<ExecutionCSV>>();
                var culture = new CultureInfo("pt-BR");
                
                for (int i = 1; i < linhas.Length; i++)
                {
                    var campos = linhas[i].Split(';');
                    if (campos.Length < 13) continue;
                    
                    var exec = new ExecutionCSV
                    {
                        Instrumento = campos[0],
                        Acao = campos[1],
                        Quantidade = int.Parse(campos[2]),
                        Preco = decimal.Parse(campos[3], culture),
                        Data = DateTime.ParseExact(campos[4], "dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                        Conta = campos[12],
                        Comissao = campos.Length > 10 ? campos[10] : ""
                    };
                    
                    if (!execucoesPorConta.ContainsKey(exec.Conta))
                        execucoesPorConta[exec.Conta] = new List<ExecutionCSV>();
                    
                    execucoesPorConta[exec.Conta].Add(exec);
                }
                
                foreach (var kvp in execucoesPorConta)
                {
                    var trades = ProcessarExecucoesCSV(kvp.Value, kvp.Key);
                    
                    foreach (var trade in trades)
                    {
                        string chave = $"{trade.Instrumento}_{trade.DataAbertura:yyyyMMddHHmmss}_{trade.DataFechamento:yyyyMMddHHmmss}_{trade.Conta}";
                        
                        if (!_tradesProcessados.Contains(chave))
                        {
                            _tradesProcessados.Add(chave);
                            SalvarTrade(trade);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Erro ao importar CSV: {ex.Message}");
            }
        }
        private List<TradeInfo> ProcessarExecucoesCSV(List<ExecutionCSV> execucoes, string nomeConta)
        {
            var trades = new List<TradeInfo>();
            var execucoesOrdenadas = execucoes.OrderBy(e => e.Data).ToList();
            
            int posicao = 0;
            decimal precoMedioEntrada = 0;
            DateTime? dataAbertura = null;
            string direcao = "";
            List<ExecutionCSV> execucoesDoTrade = new List<ExecutionCSV>();
            
            foreach (var exec in execucoesOrdenadas)
            {
                int qtdExec = exec.Acao == "Buy" ? exec.Quantidade : -exec.Quantidade;
                
                if (posicao == 0)
                {
                    posicao = qtdExec;
                    precoMedioEntrada = exec.Preco;
                    dataAbertura = exec.Data;
                    direcao = qtdExec > 0 ? "Compra" : "Venda";
                    execucoesDoTrade.Clear();
                    execucoesDoTrade.Add(exec);
                }
                else if (Math.Sign(posicao) == Math.Sign(qtdExec))
                {
                    int qtdAnterior = Math.Abs(posicao);
                    int qtdNova = Math.Abs(qtdExec);
                    precoMedioEntrada = (precoMedioEntrada * qtdAnterior + exec.Preco * qtdNova) / (qtdAnterior + qtdNova);
                    posicao += qtdExec;
                    execucoesDoTrade.Add(exec);
                }
                else
                {
                    execucoesDoTrade.Add(exec);
                    posicao += qtdExec;
                    
                    if (posicao == 0)
                    {
                        decimal totalEntrada = 0;
                        decimal totalSaida = 0;
                        decimal custos = 0;
                        int qtdTotal = 0;
                        
                        bool isLong = direcao == "Compra";
                        
                        foreach (var e in execucoesDoTrade)
                        {
                            bool isEntrada = (isLong && e.Acao == "Buy") || (!isLong && e.Acao == "Sell");
                            
                            if (isEntrada)
                            {
                                totalEntrada += e.Preco * e.Quantidade;
                                qtdTotal += e.Quantidade;
                            }
                            else
                            {
                                totalSaida += e.Preco * e.Quantidade;
                            }
                            
                            if (!string.IsNullOrEmpty(e.Comissao))
                            {
                                string custoStr = e.Comissao.Replace("$", "").Replace(" ", "").Trim();
                                if (decimal.TryParse(custoStr, NumberStyles.Any, new CultureInfo("pt-BR"), out decimal custo))
                                {
                                    custos += custo;
                                }
                            }
                        }
                        
                        decimal precoMedioE = qtdTotal > 0 ? totalEntrada / qtdTotal : 0;
                        decimal precoMedioS = qtdTotal > 0 ? totalSaida / qtdTotal : 0;
                        
                        decimal lucroBruto = isLong ? (totalSaida - totalEntrada) : (totalEntrada - totalSaida);
                        decimal lucroLiquido = lucroBruto - custos;
                        
                        var trade = new TradeInfo
                        {
                            Instrumento = exec.Instrumento,
                            DataAbertura = dataAbertura.Value,
                            DataFechamento = exec.Data,
                            Quantidade = qtdTotal,
                            Direcao = direcao,
                            PrecoEntrada = precoMedioE,
                            PrecoSaida = precoMedioS,
                            LucroBruto = lucroBruto,
                            Custos = custos,
                            LucroLiquido = lucroLiquido,
                            Duracao = exec.Data - dataAbertura.Value,
                            Conta = nomeConta,
                            Status = lucroLiquido > 0 ? "Vencedor" : (lucroLiquido < 0 ? "Perdedor" : "Zerado")
                        };
                        
                        trades.Add(trade);
                        execucoesDoTrade.Clear();
                    }
                }
            }
            
            return trades;
        }

        private void CarregarHistorico()
        {
            if (!System.IO.File.Exists(_arquivoHistorico))
                return;
            
            try
            {
                var linhas = System.IO.File.ReadAllLines(_arquivoHistorico);
                if (linhas.Length <= 1) return;
                
                var culture = new CultureInfo("pt-BR");
                
                for (int i = 1; i < linhas.Length; i++)
                {
                    var campos = linhas[i].Split(';');
                    if (campos.Length < 12) continue;
                    
                    var trade = new TradeInfo
                    {
                        Instrumento = campos[0],
                        DataAbertura = DateTime.Parse(campos[1]),
                        DataFechamento = DateTime.Parse(campos[2]),
                        Quantidade = int.Parse(campos[3]),
                        Direcao = campos[4],
                        PrecoEntrada = decimal.Parse(campos[5], culture),
                        PrecoSaida = decimal.Parse(campos[6], culture),
                        LucroBruto = decimal.Parse(campos[7], culture),
                        Custos = decimal.Parse(campos[8], culture),
                        LucroLiquido = decimal.Parse(campos[9], culture),
                        Conta = campos[10],
                        Status = campos[11]
                    };
                    
                    if (campos.Length > 12 && !string.IsNullOrEmpty(campos[12]))
                        trade.Duracao = TimeSpan.Parse(campos[12]);
                    
                    TodasOperacoes.Add(trade);
                    
                    string chave = $"{trade.Instrumento}_{trade.DataAbertura:yyyyMMddHHmmss}_{trade.DataFechamento:yyyyMMddHHmmss}_{trade.Conta}";
                    _tradesProcessados.Add(chave);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Erro ao carregar histórico: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CarregarDadosNinjaTrader()
        {
            foreach (var account in Account.All)
            {
                if (account.Connection == null || account.Connection.Status != ConnectionStatus.Connected)
                    continue;

                try
                {
                    var trades = ProcessarExecucoes(account.Executions, account.Name);

                    foreach (var trade in trades)
                    {
                        string chave = $"{trade.Instrumento}_{trade.DataAbertura:yyyyMMddHHmmss}_{trade.DataFechamento:yyyyMMddHHmmss}_{trade.Conta}";

                        if (!_tradesProcessados.Contains(chave))
                        {
                            TodasOperacoes.Add(trade);
                            _tradesProcessados.Add(chave);
                            SalvarTrade(trade);
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Erro ao carregar dados da conta {account.Name}: {ex.Message}");
                }
            }

            AplicarFiltros();
        }

        private List<TradeInfo> ProcessarExecucoes(IEnumerable<Execution> executions, string nomeConta)
        {
            var trades = new List<TradeInfo>();

            try
            {
                if (executions == null)
                    return trades;

                var listaExecucoes = executions.ToList();
                if (listaExecucoes.Count == 0)
                    return trades;

                var execucoesPorInstrumento = listaExecucoes.GroupBy(e => e.Instrument.FullName);

                foreach (var grupoInstrumento in execucoesPorInstrumento)
                {
                    var execucoesOrdenadas = grupoInstrumento.OrderBy(e => e.Time).ToList();
                    var tradesInstrumento = ProcessarExecucoesInstrumento(execucoesOrdenadas, nomeConta);
                    trades.AddRange(tradesInstrumento);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Erro ao processar execuções da conta {nomeConta}: {ex.Message}");
            }

            return trades;
        }

        private string ObterAcao(Execution exec)
        {
            var action = exec.Order.OrderAction;
            if (action == OrderAction.Buy || action == OrderAction.BuyToCover)
                return "Buy";
            return "Sell";
        }

        private List<TradeInfo> ProcessarExecucoesInstrumento(List<Execution> execucoesOrdenadas, string nomeConta)
        {
            var trades = new List<TradeInfo>();

            int posicao = 0;
            decimal precoMedioEntrada = 0;
            DateTime? dataAbertura = null;
            string direcao = "";
            List<Execution> execucoesDoTrade = new List<Execution>();

            foreach (var exec in execucoesOrdenadas)
            {
                string acao = ObterAcao(exec);
                int qtdExec = acao == "Buy" ? exec.Quantity : -exec.Quantity;

                if (posicao == 0)
                {
                    posicao = qtdExec;
                    precoMedioEntrada = (decimal)exec.Price;
                    dataAbertura = exec.Time;
                    direcao = qtdExec > 0 ? "Compra" : "Venda";
                    execucoesDoTrade.Clear();
                    execucoesDoTrade.Add(exec);
                }
                else if (Math.Sign(posicao) == Math.Sign(qtdExec))
                {
                    int qtdAnterior = Math.Abs(posicao);
                    int qtdNova = Math.Abs(qtdExec);
                    precoMedioEntrada = (precoMedioEntrada * qtdAnterior + (decimal)exec.Price * qtdNova) / (qtdAnterior + qtdNova);
                    posicao += qtdExec;
                    execucoesDoTrade.Add(exec);
                }
                else
                {
                    execucoesDoTrade.Add(exec);
                    posicao += qtdExec;

                    if (posicao == 0)
                    {
                        decimal totalEntrada = 0;
                        decimal totalSaida = 0;
                        decimal custos = 0;
                        int qtdTotal = 0;

                        bool isLong = direcao == "Compra";

                        foreach (var e in execucoesDoTrade)
                        {
                            string acaoE = ObterAcao(e);
                            bool isEntrada = (isLong && acaoE == "Buy") || (!isLong && acaoE == "Sell");

                            if (isEntrada)
                            {
                                totalEntrada += (decimal)e.Price * e.Quantity;
                                qtdTotal += e.Quantity;
                            }
                            else
                            {
                                totalSaida += (decimal)e.Price * e.Quantity;
                            }

                            custos += (decimal)e.Commission;
                        }

                        decimal precoMedioE = qtdTotal > 0 ? totalEntrada / qtdTotal : 0;
                        decimal precoMedioS = qtdTotal > 0 ? totalSaida / qtdTotal : 0;

                        decimal pointValue = (decimal)execucoesDoTrade[0].Instrument.MasterInstrument.PointValue;
                        decimal lucroBruto = isLong
                            ? (totalSaida - totalEntrada) * pointValue
                            : (totalEntrada - totalSaida) * pointValue;
                        decimal lucroLiquido = lucroBruto - custos;

                        var trade = new TradeInfo
                        {
                            Instrumento = exec.Instrument.FullName,
                            DataAbertura = dataAbertura.Value,
                            DataFechamento = exec.Time,
                            Quantidade = qtdTotal,
                            Direcao = direcao,
                            PrecoEntrada = precoMedioE,
                            PrecoSaida = precoMedioS,
                            LucroBruto = lucroBruto,
                            Custos = custos,
                            LucroLiquido = lucroLiquido,
                            Duracao = exec.Time - dataAbertura.Value,
                            Conta = nomeConta,
                            Status = lucroLiquido > 0 ? "Vencedor" : (lucroLiquido < 0 ? "Perdedor" : "Zerado")
                        };

                        trades.Add(trade);
                        execucoesDoTrade.Clear();
                    }
                }
            }

            return trades;
        }

        private void SalvarTrade(TradeInfo trade)
        {
            try
            {
                bool arquivoExiste = System.IO.File.Exists(_arquivoHistorico);
                
                using (var writer = new System.IO.StreamWriter(_arquivoHistorico, true))
                {
                    if (!arquivoExiste)
                    {
                        writer.WriteLine("Instrumento;DataAbertura;DataFechamento;Quantidade;Direcao;PrecoEntrada;PrecoSaida;LucroBruto;Custos;LucroLiquido;Conta;Status;Duracao");
                    }
                    
                    writer.WriteLine($"{trade.Instrumento};{trade.DataAbertura:yyyy-MM-dd HH:mm:ss};{trade.DataFechamento:yyyy-MM-dd HH:mm:ss};{trade.Quantidade};{trade.Direcao};{trade.PrecoEntrada};{trade.PrecoSaida};{trade.LucroBruto};{trade.Custos};{trade.LucroLiquido};{trade.Conta};{trade.Status};{trade.Duracao}");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Erro ao salvar trade: {ex.Message}");
            }
        }

        private void AplicarFiltros()
        {
            if (TodasOperacoes == null) return;
            
            var operacoesFiltradas = TodasOperacoes.AsEnumerable();
            
            if (ContaSelecionada != "Todas as Contas")
            {
                operacoesFiltradas = operacoesFiltradas.Where(t => t.Conta == ContaSelecionada);
            }
            
            DateTime inicio, fim;
            switch (PeriodoSelecionado)
            {
                case "Dia":
                    inicio = DateTime.Today;
                    fim = DateTime.Now;
                    break;
                case "Semanal":
                    inicio = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek);
                    fim = DateTime.Now;
                    break;
                case "Mensal":
                    inicio = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                    fim = DateTime.Now;
                    break;
                case "Últimos 30 dias":
                    inicio = DateTime.Today.AddDays(-30);
                    fim = DateTime.Now;
                    break;
                case "Intervalo de Datas":
                    inicio = dataInicioDatePicker?.SelectedDate ?? DateTime.Today;
                    fim = (dataFimDatePicker?.SelectedDate ?? DateTime.Today).AddDays(1).AddTicks(-1);
                    break;
                default:
                    inicio = DateTime.MinValue;
                    fim = DateTime.MaxValue;
                    break;
            }
            
            operacoesFiltradas = operacoesFiltradas.Where(t => 
                t.DataFechamento >= inicio && t.DataFechamento <= fim);
            
            OperacoesFiltradas = new ObservableCollection<TradeInfo>(operacoesFiltradas);
            Metricas = PerformanceMetrics.Calculate(OperacoesFiltradas.ToList());
            
            if (graficoCanvas != null && graficoCanvas.ActualWidth > 0)
            {
                DesenharGraficoPatrimonio(graficoCanvas);
            }
        }

        private void CarregarHistoricoSQLite()
        {
            if (!System.IO.File.Exists(_dbPath)) return;
            try
            {
                // Carregar System.Data.SQLite via reflection (sem referência em tempo de compilação)
                string dllPath = System.IO.Path.Combine(
                    System.IO.Path.GetDirectoryName(
                        System.Reflection.Assembly.GetExecutingAssembly().Location),
                    "System.Data.SQLite.dll");

                if (!System.IO.File.Exists(dllPath))
                    dllPath = @"C:\Program Files\NinjaTrader 8\bin\System.Data.SQLite.dll";

                if (!System.IO.File.Exists(dllPath))
                {
                    System.Diagnostics.Debug.WriteLine("System.Data.SQLite.dll não encontrada.");
                    return;
                }

                var sqliteAsm = System.Reflection.Assembly.LoadFrom(dllPath);
                var connType  = sqliteAsm.GetType("System.Data.SQLite.SQLiteConnection");
                var cmdType   = sqliteAsm.GetType("System.Data.SQLite.SQLiteCommand");

                string connStr = $"Data Source={_dbPath};Read Only=True;Version=3;";
                var conn = (IDisposable)Activator.CreateInstance(connType, connStr);
                using (conn)
                {
                    connType.GetMethod("Open").Invoke(conn, null);

                    string sql = @"
                        SELECT a.Name, mi.Name, mi.PointValue,
                               e.Price, e.Quantity, e.Commission,
                               e.IsEntry, e.IsExit, e.MarketPosition, e.Time,
                               i.Expiry, e.Position
                        FROM Executions e
                        JOIN Accounts a           ON a.Id = e.Account
                        JOIN Instruments i        ON i.Id = e.Instrument
                        JOIN MasterInstruments mi ON mi.Id = i.MasterInstrument
                        ORDER BY e.Time";

                    var cmd = (IDisposable)Activator.CreateInstance(cmdType, sql, conn);
                    using (cmd)
                    {
                        var readerObj = cmdType.GetMethod("ExecuteReader", Type.EmptyTypes).Invoke(cmd, null);
                        var readerDisp = (IDisposable)readerObj;
                        using (readerDisp)
                        {
                            var readerType  = readerObj.GetType();
                            var readMethod  = readerType.GetMethod("Read");
                            var getStringM  = readerType.GetMethod("GetString",  new[] { typeof(int) });
                            var getDoubleM  = readerType.GetMethod("GetDouble",  new[] { typeof(int) });
                            var getInt32M   = readerType.GetMethod("GetInt32",   new[] { typeof(int) });
                            var getInt64M   = readerType.GetMethod("GetInt64",   new[] { typeof(int) });

                            var execucoesPorContaInstrumento = new Dictionary<string, List<ExecucaoSQLite>>();

                            while ((bool)readMethod.Invoke(readerObj, null))
                            {
                                string  conta       = (string) getStringM.Invoke(readerObj, new object[] { 0 });
                                string  masterName  = (string) getStringM.Invoke(readerObj, new object[] { 1 });
                                decimal pointValue  = (decimal)(double)getDoubleM.Invoke(readerObj, new object[] { 2 });
                                decimal preco       = (decimal)(double)getDoubleM.Invoke(readerObj, new object[] { 3 });
                                int     quantidade  = (int)    getInt32M.Invoke(readerObj, new object[] { 4 });
                                decimal comissao    = (decimal)(double)getDoubleM.Invoke(readerObj, new object[] { 5 });
                                int     isEntry     = (int)    getInt32M.Invoke(readerObj, new object[] { 6 });
                                int     isExit      = (int)    getInt32M.Invoke(readerObj, new object[] { 7 });
                                int     marketPos   = (int)    getInt32M.Invoke(readerObj, new object[] { 8 });
                                long    ticks       = (long)   getInt64M.Invoke(readerObj, new object[] { 9 });
                                DateTime tempo      = new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
                                long    expiryTicks   = (long)   getInt64M.Invoke(readerObj, new object[] { 10 });
                                int     posicaoSQLite = (int)    getInt32M.Invoke(readerObj, new object[] { 11 });
                                // Construir nome completo igual ao NT8 API: "MNQ 03-26"
                                // Se Expiry > 0 e valido, adicionar sufixo MM-yy; caso contrario usar so o nome master
                                string instrumento;
                                if (expiryTicks > 0)
                                {
                                    DateTime expiry = new DateTime(expiryTicks, DateTimeKind.Utc);
                                    instrumento = $"{masterName} {expiry:MM-yy}";
                                }
                                else
                                {
                                    instrumento = masterName;
                                }

                                // Acao sera determinada em ProcessarExecucoesSQLite pelo delta de PosicaoApos
                                string chaveGrupo = $"{conta}|{instrumento}";
                                if (!execucoesPorContaInstrumento.ContainsKey(chaveGrupo))
                                    execucoesPorContaInstrumento[chaveGrupo] = new List<ExecucaoSQLite>();

                                execucoesPorContaInstrumento[chaveGrupo].Add(new ExecucaoSQLite
                                {
                                    Acao        = "",
                                    Quantidade  = quantidade,
                                    Preco       = preco,
                                    Tempo       = tempo,
                                    Comissao    = comissao,
                                    Instrumento = instrumento,
                                    PointValue  = pointValue,
                                    Conta       = conta,
                                    PosicaoApos = posicaoSQLite
                                });
                            }

                            foreach (var kvp in execucoesPorContaInstrumento)
                            {
                                string conta2 = kvp.Value[0].Conta;
                                var trades = ProcessarExecucoesSQLite(kvp.Value, conta2);
                                foreach (var trade in trades)
                                {
                                    string chave = $"{trade.Instrumento}_{trade.DataAbertura:yyyyMMddHHmmss}_{trade.DataFechamento:yyyyMMddHHmmss}_{trade.Conta}";
                                    if (!_tradesProcessados.Contains(chave))
                                    {
                                        TodasOperacoes.Add(trade);
                                        _tradesProcessados.Add(chave);
                                        SalvarTrade(trade);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Erro ao carregar SQLite: {ex.Message}");
            }
        }

        private List<TradeInfo> ProcessarExecucoesSQLite(List<ExecucaoSQLite> execucoes, string nomeConta)
        {
            var trades = new List<TradeInfo>();
            var execucoesOrdenadas = execucoes.OrderBy(e => e.Tempo).ToList();

            // posicaoAnterior: rastreia Position do SQLite do fill anterior dentro deste grupo
            // O delta (PosicaoApos - posicaoAnterior) determina Buy (delta>0) ou Sell (delta<0)
            // Isso substitui o mapeamento IsEntry/IsExit/MarketPosition que produzia resultados incorretos
            int posicaoAnterior = 0;

            int posicao = 0;
            decimal precoMedioEntrada = 0;
            DateTime? dataAbertura = null;
            string direcao = "";
            List<ExecucaoSQLite> execucoesDoTrade = new List<ExecucaoSQLite>();

            foreach (var exec in execucoesOrdenadas)
            {
                // Determinar Buy/Sell pelo delta do campo Position do SQLite
                int delta = exec.PosicaoApos - posicaoAnterior;
                exec.Acao = delta > 0 ? "Buy" : "Sell";
                posicaoAnterior = exec.PosicaoApos;

                int qtdExec = exec.Acao == "Buy" ? exec.Quantidade : -exec.Quantidade;

                if (posicao == 0)
                {
                    posicao = qtdExec;
                    precoMedioEntrada = exec.Preco;
                    dataAbertura = exec.Tempo;
                    direcao = qtdExec > 0 ? "Compra" : "Venda";
                    execucoesDoTrade.Clear();
                    execucoesDoTrade.Add(exec);
                }
                else if (Math.Sign(posicao) == Math.Sign(qtdExec))
                {
                    int qtdAnterior = Math.Abs(posicao);
                    int qtdNova = Math.Abs(qtdExec);
                    precoMedioEntrada = (precoMedioEntrada * qtdAnterior + exec.Preco * qtdNova) / (qtdAnterior + qtdNova);
                    posicao += qtdExec;
                    execucoesDoTrade.Add(exec);
                }
                else
                {
                    execucoesDoTrade.Add(exec);
                    posicao += qtdExec;

                    if (posicao == 0)
                    {
                        decimal totalEntrada = 0, totalSaida = 0, custos = 0;
                        int qtdTotal = 0;
                        bool isLong = direcao == "Compra";
                        decimal pointValue = execucoesDoTrade[0].PointValue;

                        foreach (var e in execucoesDoTrade)
                        {
                            bool isEntrada = (isLong && e.Acao == "Buy") || (!isLong && e.Acao == "Sell");
                            if (isEntrada)
                            {
                                totalEntrada += e.Preco * e.Quantidade;
                                qtdTotal += e.Quantidade;
                            }
                            else
                            {
                                totalSaida += e.Preco * e.Quantidade;
                            }
                            custos += e.Comissao;
                        }

                        decimal precoMedioE = qtdTotal > 0 ? totalEntrada / qtdTotal : 0;
                        decimal precoMedioS = qtdTotal > 0 ? totalSaida / qtdTotal : 0;
                        decimal lucroBruto  = isLong
                            ? (totalSaida - totalEntrada) * pointValue
                            : (totalEntrada - totalSaida) * pointValue;
                        decimal lucroLiquido = lucroBruto - custos;

                        trades.Add(new TradeInfo
                        {
                            Instrumento    = exec.Instrumento,
                            DataAbertura   = dataAbertura.Value,
                            DataFechamento = exec.Tempo,
                            Quantidade     = qtdTotal,
                            Direcao        = direcao,
                            PrecoEntrada   = precoMedioE,
                            PrecoSaida     = precoMedioS,
                            LucroBruto     = lucroBruto,
                            Custos         = custos,
                            LucroLiquido   = lucroLiquido,
                            Duracao        = exec.Tempo - dataAbertura.Value,
                            Conta          = nomeConta,
                            Status         = lucroLiquido > 0 ? "Vencedor" : (lucroLiquido < 0 ? "Perdedor" : "Zerado")
                        });
                        execucoesDoTrade.Clear();
                    }
                }
            }
            return trades;
        }

        private class ExecucaoSQLite
        {
            public string Acao { get; set; }           // "Buy" ou "Sell" ? calculado em ProcessarExecucoesSQLite via delta de PosicaoApos
            public int Quantidade { get; set; }
            public decimal Preco { get; set; }
            public DateTime Tempo { get; set; }
            public decimal Comissao { get; set; }
            public string Instrumento { get; set; }
            public decimal PointValue { get; set; }
            public string Conta { get; set; }
            public int PosicaoApos { get; set; }       // e.Position do SQLite: posição líquida acumulada APÔS o fill (sinal indica direção)
        }

        private class ExecutionCSV
        {
            public string Instrumento { get; set; }
            public string Acao { get; set; }
            public int Quantidade { get; set; }
            public decimal Preco { get; set; }
            public DateTime Data { get; set; }
            public string Conta { get; set; }
            public string Comissao { get; set; }
        }
    }
}
