using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml.Serialization;

namespace MonitorDesempenho
{
    // Mostra a [Description] dos enums no PropertyGrid (nomes em português com acento).
    public class EnumDescConverter : EnumConverter
    {
        public EnumDescConverter(Type t) : base(t) { }

        static string Desc(FieldInfo fi)
        {
            var a = (DescriptionAttribute)Attribute.GetCustomAttribute(fi, typeof(DescriptionAttribute));
            return a != null ? a.Description : fi.Name;
        }

        public static string Texto(object v)
        {
            var fi = v.GetType().GetField(v.ToString());
            return fi != null ? Desc(fi) : v.ToString();
        }

        public override object ConvertTo(ITypeDescriptorContext c, CultureInfo cu, object v, Type destino)
        {
            if (destino == typeof(string) && v != null && v.GetType().IsEnum) return Texto(v);
            return base.ConvertTo(c, cu, v, destino);
        }

        public override object ConvertFrom(ITypeDescriptorContext c, CultureInfo cu, object v)
        {
            var s = v as string;
            if (s != null)
                foreach (var fi in EnumType.GetFields(BindingFlags.Public | BindingFlags.Static))
                    if (Desc(fi) == s || fi.Name == s) return fi.GetValue(null);
            return base.ConvertFrom(c, cu, v);
        }
    }

    [TypeConverter(typeof(EnumDescConverter))]
    public enum Modo
    {
        [Description("Número")] Numero,
        [Description("Gráfico")] Grafico,
        [Description("Número + mini gráfico")] Mini
    }

    [TypeConverter(typeof(EnumDescConverter))]
    public enum Disposicao
    {
        [Description("Vertical (lista)")] Vertical,
        [Description("Horizontal (barra)")] Horizontal
    }

    [TypeConverter(typeof(EnumDescConverter))]
    public enum Canto
    {
        [Description("Livre (onde foi arrastado)")] Livre,
        [Description("Superior esquerdo")] SupEsq,
        [Description("Superior direito")] SupDir,
        [Description("Inferior esquerdo")] InfEsq,
        [Description("Inferior direito")] InfDir,
        [Description("Topo, centralizado")] Topo
    }

    public class ModuloCfg
    {
        public ModuloCfg()
        {
            Modo = Modo.Numero;
            Cor = Color.FromArgb(0x4F, 0xC3, 0xF7);
            Casas = -1;
            Rotulo = "";
            Unidade = "";
        }

        [Browsable(false)]
        public string SensorId { get; set; }

        [XmlIgnore, Category("1. Módulo"), DisplayName("Sensor"), ReadOnly(true)]
        public string SensorNome { get; set; }

        [Category("1. Módulo"), DisplayName("Rótulo"), Description("Texto que aparece antes do valor.")]
        public string Rotulo { get; set; }

        [Category("1. Módulo"), DisplayName("Exibição"), Description("Número, gráfico ou número com um mini gráfico ao lado.")]
        public Modo Modo { get; set; }

        [XmlIgnore, Category("1. Módulo"), DisplayName("Cor")]
        public Color Cor { get; set; }

        [Browsable(false)]
        public int CorArgb { get { return Cor.ToArgb(); } set { Cor = Color.FromArgb(value); } }

        [Category("2. Valor"), DisplayName("Casas decimais"), Description("-1 = padrão do sensor.")]
        public int Casas { get; set; }

        [Category("2. Valor"), DisplayName("Unidade"), Description("Vazio = unidade do sensor.")]
        public string Unidade { get; set; }

        [Category("2. Valor"), DisplayName("Alerta acima de"), Description("O valor fica vermelho quando passa disto. 0 = desligado.")]
        public double Alerta { get; set; }

        [Category("3. Gráfico"), DisplayName("Escala mínima")]
        public double Min { get; set; }

        [Category("3. Gráfico"), DisplayName("Escala máxima"), Description("0 = automática (100 para %, °C; o total para RAM/VRAM).")]
        public double Max { get; set; }

        public override string ToString()
        {
            return (string.IsNullOrEmpty(Rotulo) ? SensorId : Rotulo) + "   —   " + EnumDescConverter.Texto(Modo);
        }
    }

    public class AppCfg
    {
        public AppCfg()
        {
            FonteNome = "Segoe UI Semibold";
            TamanhoFonte = 10;
            CorFundo = Color.FromArgb(12, 14, 18);
            OpacidadeFundo = 60;
            CorValor = Color.White;
            Contorno = true;
            Largura = 230;
            AlturaGrafico = 34;
            LarguraCelula = 150;
            Disposicao = Disposicao.Vertical;
            Canto = Canto.SupEsq;
            Margem = 12;
            X = 40; Y = 40;
            Intervalo = 1000;
            TabletAlertaCpu = 85; TabletAlertaGpu = 80;
            Travado = true;
            Visivel = true;
            Modulos = new List<ModuloCfg>();
        }

        [Category("Aparência"), DisplayName("Fonte"), Description("Nome da fonte do Windows (ex.: Segoe UI Semibold, Consolas, Bahnschrift).")]
        public string FonteNome { get; set; }

        [Category("Aparência"), DisplayName("Tamanho da fonte")]
        public float TamanhoFonte { get; set; }

        [XmlIgnore, Category("Aparência"), DisplayName("Cor do fundo")]
        public Color CorFundo { get; set; }
        [Browsable(false)]
        public int CorFundoArgb { get { return CorFundo.ToArgb(); } set { CorFundo = Color.FromArgb(value); } }

        [Category("Aparência"), DisplayName("Opacidade do fundo (%)"), Description("0 = só o texto, 100 = fundo sólido.")]
        public int OpacidadeFundo { get; set; }

        [XmlIgnore, Category("Aparência"), DisplayName("Cor dos valores")]
        public Color CorValor { get; set; }
        [Browsable(false)]
        public int CorValorArgb { get { return CorValor.ToArgb(); } set { CorValor = Color.FromArgb(value); } }

        [Category("Aparência"), DisplayName("Contorno no texto"), Description("Sombra preta em volta das letras, para ler sobre fundo claro.")]
        public bool Contorno { get; set; }

        [Category("Tamanho"), DisplayName("Largura (vertical)")]
        public int Largura { get; set; }

        [Category("Tamanho"), DisplayName("Altura dos gráficos")]
        public int AlturaGrafico { get; set; }

        [Category("Tamanho"), DisplayName("Largura do gráfico (horizontal)"), Description("Largura de cada gráfico quando a disposição é horizontal.")]
        public int LarguraCelula { get; set; }

        [Category("Posição"), DisplayName("Disposição")]
        public Disposicao Disposicao { get; set; }

        [Category("Posição"), DisplayName("Canto da tela")]
        public Canto Canto { get; set; }

        [Category("Posição"), DisplayName("Margem do canto")]
        public int Margem { get; set; }

        [Browsable(false)] public int X { get; set; }
        [Browsable(false)] public int Y { get; set; }

        [Category("Comportamento"), DisplayName("Intervalo de atualização (ms)"), Description("250 a 5000.")]
        public int Intervalo { get; set; }

        [Category("Comportamento"), DisplayName("Travado (clique atravessa)"), Description("Travado: o mouse passa por cima. Destravado: dá para arrastar. Atalho Ctrl+Shift+F11.")]
        public bool Travado { get; set; }

        [Category("Comportamento"), DisplayName("Overlay visível"), Description("Atalho Ctrl+Shift+F10.")]
        public bool Visivel { get; set; }

        [Category("Comportamento"), DisplayName("Mostrar dentro do jogo (RTSS)"), Description("Escreve os números no OSD do RivaTuner. Funciona até em tela cheia exclusiva. Gráficos aparecem como número.")]
        public bool OsdRtss { get; set; }

        [Category("Comportamento"), DisplayName("Iniciar com o Windows"), Description("Abre o monitor sozinho quando você entra no Windows. Também fica no menu do ícone perto do relógio.")]
        public bool IniciarComWindows { get; set; }

        [Category("Tablet"), DisplayName("Enviar para o tablet"), Description("Manda as leituras para o app Painel PC pela rede local.")]
        public bool Tablet { get; set; }

        [Category("Tablet"), DisplayName("Endereço do tablet"), Description("Vazio = procura sozinho na rede. O IP aparece na tela do app.")]
        public string TabletIp { get; set; }

        [Category("Tablet"), DisplayName("Alerta da CPU (°C)"), Description("O tablet pisca a partir desta temperatura. 0 = desligado.")]
        public int TabletAlertaCpu { get; set; }

        [Category("Tablet"), DisplayName("Alerta da GPU (°C)"), Description("O tablet pisca a partir desta temperatura. 0 = desligado.")]
        public int TabletAlertaGpu { get; set; }

        [Browsable(false)] public string TabletChave { get; set; }
        [Browsable(false)] public string ClimaNome { get; set; }
        [Browsable(false)] public double ClimaLat { get; set; }
        [Browsable(false)] public double ClimaLon { get; set; }

        [Browsable(false)] public bool Inicializado { get; set; }
        [Browsable(false)] public List<ModuloCfg> Modulos { get; set; }

        public static string Caminho
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.xml"); }
        }

        public static AppCfg Carregar()
        {
            try
            {
                if (File.Exists(Caminho))
                    using (var f = File.OpenRead(Caminho))
                    {
                        var c = (AppCfg)new XmlSerializer(typeof(AppCfg)).Deserialize(f);
                        if (c.Modulos == null) c.Modulos = new List<ModuloCfg>();
                        return c;
                    }
            }
            catch { }
            return new AppCfg();
        }

        public void Salvar()
        {
            try
            {
                string tmp = Caminho + ".tmp";
                using (var f = File.Create(tmp))
                    new XmlSerializer(typeof(AppCfg)).Serialize(f, this);
                if (File.Exists(Caminho)) File.Delete(Caminho);
                File.Move(tmp, Caminho);
            }
            catch { }
        }
    }
}
