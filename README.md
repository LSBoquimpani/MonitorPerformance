# MonitorPerformance

**NinjaTrader 8 AddOn** para monitoramento de performance de trading em tempo real.

## Funcionalidades

- **Resumo de Performance**: Saldo líquido, lucro/prejuízo bruto, fator de lucro, custos, drawdown máximo
- **Operações**: Tabela completa de trades com filtro por conta e período
- **Gráfico de Patrimônio**: Curva de equity interativa com crosshair e tooltip
- **Filtros**: Por conta, período (Dia, Semanal, Mensal, Últimos 30 dias, Intervalo de Datas)
- **Tempo real**: Monitoramento automático de novas execuções via polling a cada 2 segundos
- **Histórico**: Importação de dados via SQLite do NinjaTrader e CSV

## Arquivos

| Arquivo | Descrição |
|---|---|
| `MonitorPerformanceAddOn.cs` | Ponto de entrada do AddOn, registro no menu New |
| `MonitorPerformanceWindow.cs` | Janela principal WPF com UI completa |
| `PerformanceMetrics.cs` | Cálculo de métricas (taxa de acerto, drawdown, sequências, etc.) |
| `TradeInfo.cs` | Modelo de dados de um trade |

## Instalação

1. Copiar os 4 arquivos `.cs` para:  
   `Documentos\NinjaTrader 8\bin\Custom\AddOns\MonitorPerformance\`
2. No NinjaTrader 8: **Tools → NinjaScript Editor → F5** (compilar)
3. Acessar via menu **New → Monitor de Performance**

## Requisitos

- NinjaTrader 8
- Conexão ativa com corretora (Rithmic, Interactive Brokers, etc.)
