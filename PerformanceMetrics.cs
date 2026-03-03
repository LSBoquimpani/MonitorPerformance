using System;
using System.Collections.Generic;
using System.Linq;

namespace NinjaTrader.NinjaScript.AddOns
{
    /// <summary>
    /// Metricas calculadas a partir de uma lista de trades.
    /// Classe propria para evitar conflito com o namespace
    /// NinjaTrader.NinjaScript.PerformanceMetrics do NinjaTrader.
    /// </summary>
    public class PerformanceMetrics
    {
        // --- Financeiro ---
        public decimal ResultadoLiqTotal          { get; set; }   // lucro liquido total
        public decimal ResultadoTotal             { get; set; }   // alias = mesmo valor
        public decimal LucroBruto                 { get; set; }
        public decimal PrejuizoBruto              { get; set; }   // valor negativo
        public decimal Custos                     { get; set; }
        public decimal FatorLucro                 { get; set; }

        // --- Operacoes ---
        public int     NumeroTotalOperacoes       { get; set; }
        public int     OperacoesVencedoras        { get; set; }
        public int     OperacoesPerdedoras        { get; set; }
        public int     OperacoesZeradas           { get; set; }
        public decimal PercentualVencedoras       { get; set; }   // 0-100

        // --- Medias ---
        public decimal MediaLucroPrejuizo         { get; set; }   // media de todos os trades
        public decimal MediaOperacoesVencedoras   { get; set; }   // media dos vencedores
        public decimal MediaOperacoesPerdedoras   { get; set; }   // media dos perdedores
        public decimal RazaoMediaLucroMediaPrejuizo { get; set; } // |media venc| / |media perd|

        // --- Extremos ---
        public decimal MaiorOperacaoVencedora     { get; set; }
        public decimal MaiorOperacaoPerdedora     { get; set; }   // valor negativo

        // --- Sequencias ---
        public int     MaiorSequenciaVencedora    { get; set; }
        public int     MaiorSequenciaPerdedora    { get; set; }

        // --- Tempo ---
        public TimeSpan MediaTempoOpVencedoras    { get; set; }
        public TimeSpan MediaTempoOpPerdedoras    { get; set; }
        public TimeSpan TempoMedioOperacaoTotal   { get; set; }
        public decimal  PercentualTempoMercado    { get; set; }

        // --- Capital ---
        public int     MaximoAcoesContratos       { get; set; }
        public decimal RetornoCapitalInicial      { get; set; }
        public decimal PatrimonioMaximo           { get; set; }

        // --- Drawdown topo ao fundo (mark-to-market) ---
        public decimal DeclinioMaximoTopoFundo    { get; set; }
        public decimal DrawdownPercTopoFundo      { get; set; }

        // --- Drawdown trade a trade ---
        public decimal DeclinioMaximoTradeATrade  { get; set; }
        public decimal DrawdownPercTradeATrade    { get; set; }

        /// <summary>
        /// Calcula as metricas a partir de uma lista de TradeInfo.
        /// </summary>
        public static PerformanceMetrics Calculate(List<TradeInfo> trades)
        {
            var m = new PerformanceMetrics();

            if (trades == null || trades.Count == 0)
                return m;

            var venc  = trades.Where(t => t.LucroLiquido > 0).ToList();
            var perd  = trades.Where(t => t.LucroLiquido < 0).ToList();
            var zeros = trades.Where(t => t.LucroLiquido == 0).ToList();

            m.NumeroTotalOperacoes    = trades.Count;
            m.OperacoesVencedoras     = venc.Count;
            m.OperacoesPerdedoras     = perd.Count;
            m.OperacoesZeradas        = zeros.Count;
            m.PercentualVencedoras    = trades.Count > 0
                ? Math.Round((decimal)venc.Count / trades.Count * 100, 2) : 0;

            m.LucroBruto   = venc.Sum(t => t.LucroLiquido);
            m.PrejuizoBruto = perd.Sum(t => t.LucroLiquido);   // negativo
            m.Custos        = trades.Sum(t => t.Custos);

            m.ResultadoLiqTotal = trades.Sum(t => t.LucroLiquido);
            m.ResultadoTotal    = m.ResultadoLiqTotal;

            m.FatorLucro = m.PrejuizoBruto != 0
                ? Math.Round(Math.Abs(m.LucroBruto / m.PrejuizoBruto), 2)
                : (m.LucroBruto > 0 ? 999m : 0m);

            m.MediaLucroPrejuizo       = trades.Count > 0 ? Math.Round(m.ResultadoLiqTotal / trades.Count, 2) : 0;
            m.MediaOperacoesVencedoras = venc.Count > 0  ? Math.Round(m.LucroBruto / venc.Count, 2)   : 0;
            m.MediaOperacoesPerdedoras = perd.Count > 0  ? Math.Round(m.PrejuizoBruto / perd.Count, 2) : 0;

            m.RazaoMediaLucroMediaPrejuizo = m.MediaOperacoesPerdedoras != 0
                ? Math.Round(Math.Abs(m.MediaOperacoesVencedoras / m.MediaOperacoesPerdedoras), 2)
                : (m.MediaOperacoesVencedoras > 0 ? 999m : 0m);

            m.MaiorOperacaoVencedora = venc.Count > 0 ? venc.Max(t => t.LucroLiquido)    : 0;
            m.MaiorOperacaoPerdedora = perd.Count > 0 ? perd.Min(t => t.LucroLiquido)    : 0;

            // Sequencias
            int seqV = 0, maxV = 0, seqD = 0, maxD = 0;
            foreach (var t in trades.OrderBy(x => x.DataFechamento))
            {
                if      (t.LucroLiquido > 0) { seqV++; seqD = 0; if (seqV > maxV) maxV = seqV; }
                else if (t.LucroLiquido < 0) { seqD++; seqV = 0; if (seqD > maxD) maxD = seqD; }
                else                         { seqV = 0; seqD = 0; }
            }
            m.MaiorSequenciaVencedora = maxV;
            m.MaiorSequenciaPerdedora = maxD;

            // Tempo medio
            if (venc.Count > 0)
                m.MediaTempoOpVencedoras = TimeSpan.FromSeconds(venc.Average(t => t.Duracao.TotalSeconds));
            if (perd.Count > 0)
                m.MediaTempoOpPerdedoras = TimeSpan.FromSeconds(perd.Average(t => t.Duracao.TotalSeconds));
            if (trades.Count > 0)
                m.TempoMedioOperacaoTotal = TimeSpan.FromSeconds(trades.Average(t => t.Duracao.TotalSeconds));

            m.MaximoAcoesContratos = trades.Count > 0 ? trades.Max(t => t.Quantidade) : 0;

            // Drawdown topo ao fundo (equity curve contínua)
            decimal pico = 0, equity = 0, maxDD = 0;
            decimal patrimonioMax = 0;
            foreach (var t in trades.OrderBy(x => x.DataFechamento))
            {
                equity += t.LucroLiquido;
                if (equity > pico) pico = equity;
                if (equity > patrimonioMax) patrimonioMax = equity;
                decimal dd = pico - equity;
                if (dd > maxDD) maxDD = dd;
            }
            m.PatrimonioMaximo         = patrimonioMax;
            m.DeclinioMaximoTopoFundo  = maxDD;
            m.DrawdownPercTopoFundo    = m.ResultadoLiqTotal != 0
                ? Math.Round(maxDD / Math.Abs(m.ResultadoLiqTotal) * 100, 2) : 0;

            // Drawdown trade a trade
            decimal equityT = 0, picoT = 0, maxDDT = 0;
            foreach (var t in trades.OrderBy(x => x.DataFechamento))
            {
                equityT += t.LucroLiquido;
                if (equityT > picoT) picoT = equityT;
                decimal ddT = picoT - equityT;
                if (ddT > maxDDT) maxDDT = ddT;
            }
            m.DeclinioMaximoTradeATrade = maxDDT;
            m.DrawdownPercTradeATrade   = m.ResultadoLiqTotal != 0
                ? Math.Round(maxDDT / Math.Abs(m.ResultadoLiqTotal) * 100, 2) : 0;

            return m;
        }
    }
}
