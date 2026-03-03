using System;

namespace NinjaTrader.NinjaScript.AddOns
{
    // Modelo de dados de um trade — usado pela UI.
    // Lógica de preenchimento será implementada nos passos seguintes.
    public class TradeInfo
    {
        public string   Instrumento    { get; set; }
        public DateTime DataAbertura   { get; set; }
        public DateTime DataFechamento { get; set; }
        public int      Quantidade     { get; set; }
        public string   Direcao        { get; set; }
        public decimal  PrecoEntrada   { get; set; }
        public decimal  PrecoSaida     { get; set; }
        public decimal  LucroBruto     { get; set; }
        public decimal  Custos         { get; set; }
        public decimal  LucroLiquido   { get; set; }
        public string   Conta          { get; set; }
        public string   Status         { get; set; }
        public TimeSpan Duracao        { get; set; }
    }
}
