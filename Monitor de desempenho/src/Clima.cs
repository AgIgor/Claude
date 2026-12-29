using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MonitorDesempenho
{
    // Previsão do tempo para o tablet, do Open-Meteo (grátis, sem cadastro, CC BY 4.0).
    // Só consulta a cidade escolhida pela pessoa; nunca tenta descobrir onde o PC está.
    public class Clima
    {
        public class Lugar
        {
            public string Nome; public double Lat, Lon;
            public override string ToString() { return Nome; }
        }

        const int ACada = 15 * 60000, SeFalhar = 2 * 60000;
        readonly System.Threading.Timer relogio;
        readonly object trava = new object();
        Lugar lugar;
        volatile string json;
        volatile int versao;

        public string Json { get { return json; } }
        public int Versao { get { return versao; } }   // muda quando há previsão nova

        public Clima() { relogio = new System.Threading.Timer(x => Atualizar(), null, Timeout.Infinite, Timeout.Infinite); }

        public void Escolher(Lugar l)
        {
            lock (trava)
            {
                if (l != null && lugar != null && l.Nome == lugar.Nome && l.Lat == lugar.Lat && l.Lon == lugar.Lon) return;
                lugar = l; json = null;
            }
            relogio.Change(l == null ? Timeout.Infinite : 0, Timeout.Infinite);
        }

        void Atualizar()
        {
            Lugar l; lock (trava) l = lugar;
            if (l == null) return;
            int proxima = ACada;
            try
            {
                string j = Montar(l, Baixar("https://api.open-meteo.com/v1/forecast?latitude=" + C(l.Lat) + "&longitude=" + C(l.Lon) +
                    "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,weather_code,wind_speed_10m" +
                    "&hourly=temperature_2m,precipitation_probability,weather_code,is_day&forecast_hours=9" +
                    "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset&forecast_days=5&timezone=auto"));
                lock (trava) if (l == lugar) { json = j; versao++; }
            }
            catch (WebException) { proxima = SeFalhar; }   // sem internet: tenta de novo, o tablet guarda a última
            catch (IOException) { proxima = SeFalhar; }
            catch (Exception e) { Program.Registrar(e); }
            lock (trava) if (l == lugar) relogio.Change(proxima, Timeout.Infinite);
        }

        public static List<Lugar> Procurar(string nome)
        {
            var r = new List<Lugar>();
            object lista;
            if (!Baixar("https://geocoding-api.open-meteo.com/v1/search?count=10&language=pt&format=json&name=" + Uri.EscapeDataString(nome.Trim())).TryGetValue("results", out lista)) return r;
            foreach (Dictionary<string, object> x in (ArrayList)lista)
            {
                string n = T(x, "name");
                foreach (var k in new[] { "admin1", "country" }) if (T(x, k).Length > 0 && !(k == "admin1" && T(x, k) == n)) n += ", " + T(x, k);
                r.Add(new Lugar { Nome = n, Lat = Math.Round(N(x["latitude"]), 2), Lon = Math.Round(N(x["longitude"]), 2) });
            }
            return r;
        }

        static string C(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        static double N(object o) { return o == null ? double.NaN : Convert.ToDouble(o, CultureInfo.InvariantCulture); }
        static string T(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) && o != null ? o.ToString() : ""; }

        static Dictionary<string, object> Baixar(string url)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2, que o .NET 4 não liga sozinho
            var w = (HttpWebRequest)WebRequest.Create(url);
            w.Timeout = w.ReadWriteTimeout = 12000;
            w.UserAgent = "PainelPC";
            using (var r = w.GetResponse())
            using (var s = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(s.ReadToEnd());
        }

        static string Montar(Lugar l, Dictionary<string, object> d)
        {
            var a = (Dictionary<string, object>)d["current"];
            var h = (Dictionary<string, object>)d["hourly"];
            var dd = (Dictionary<string, object>)d["daily"];
            Func<Dictionary<string, object>, string, int, object> em = (o, k, i) => ((ArrayList)o[k])[i];
            var horas = new List<object>(); var dias = new List<object>();
            for (int i = 1; i < ((ArrayList)h["time"]).Count; i++)   // a hora 0 é a atual
                horas.Add(new object[] { ((string)em(h, "time", i)).Substring(11, 2) + "h", em(h, "temperature_2m", i), em(h, "precipitation_probability", i), em(h, "weather_code", i), em(h, "is_day", i) });
            var pt = CultureInfo.GetCultureInfo("pt-BR");
            for (int i = 0; i < ((ArrayList)dd["time"]).Count; i++)
            {
                var dia = DateTime.ParseExact((string)em(dd, "time", i), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                dias.Add(new object[] { i == 0 ? "Hoje" : pt.DateTimeFormat.GetAbbreviatedDayName(dia.DayOfWeek).TrimEnd('.'), em(dd, "weather_code", i), em(dd, "temperature_2m_max", i), em(dd, "temperature_2m_min", i), em(dd, "precipitation_probability_max", i) });
            }
            string cidade = l.Nome.Split(',')[0];
            return new JavaScriptSerializer().Serialize(new Dictionary<string, object> {
                { "cidade", cidade }, { "t", a["temperature_2m"] }, { "sens", a["apparent_temperature"] }, { "umid", a["relative_humidity_2m"] },
                { "vento", a["wind_speed_10m"] }, { "cod", a["weather_code"] }, { "dia", a["is_day"] },
                { "nasce", ((string)em(dd, "sunrise", 0)).Substring(11) }, { "poe", ((string)em(dd, "sunset", 0)).Substring(11) },
                { "em", DateTime.Now.ToString("HH:mm") }, { "horas", horas }, { "dias", dias } });
        }
    }

    class EscolherCidade : Form
    {
        readonly TextBox nome = new TextBox { Left = 14, Top = 38, Width = 290 };
        readonly Button buscar = new Button { Text = "Buscar", Left = 312, Top = 36, Width = 90, Height = 27 };
        readonly ListBox lista = new ListBox { Left = 14, Top = 74, Width = 388, Height = 150, IntegralHeight = false };
        readonly Label aviso = new Label { Left = 14, Top = 232, Width = 200, Height = 34 };
        readonly Button ok = new Button { Text = "Usar esta", Left = 216, Top = 236, Width = 90, Height = 28, Enabled = false, DialogResult = DialogResult.OK };
        readonly Button nao = new Button { Text = "Cancelar", Left = 312, Top = 236, Width = 90, Height = 28, DialogResult = DialogResult.Cancel };
        public Clima.Lugar Lugar { get { return lista.SelectedItem as Clima.Lugar; } }

        public EscolherCidade(string atual)
        {
            Text = "Cidade do clima"; ClientSize = new Size(416, 276); Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            Controls.Add(new Label { Left = 14, Top = 14, Width = 388, Text = string.IsNullOrEmpty(atual) ? "Digite só o nome da cidade:" : "Atual: " + atual + ". Digite outra para trocar:" });
            Controls.AddRange(new Control[] { nome, buscar, lista, aviso, ok, nao });
            AcceptButton = buscar; CancelButton = nao;
            buscar.Click += (s, e) => Buscar();
            lista.SelectedIndexChanged += (s, e) => ok.Enabled = Lugar != null;
            lista.DoubleClick += (s, e) => { if (Lugar != null) DialogResult = DialogResult.OK; };
        }

        void Buscar()
        {
            string n = nome.Text.Trim();
            if (n.Length < 2) return;
            buscar.Enabled = false; aviso.Text = "Procurando…"; lista.Items.Clear(); ok.Enabled = false;
            ThreadPool.QueueUserWorkItem(x =>
            {
                List<Clima.Lugar> r = null;
                try { r = Clima.Procurar(n); } catch (Exception) { }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        buscar.Enabled = true;
                        aviso.Text = r == null ? "Sem resposta. Confira a internet." : r.Count == 0 ? "Nenhuma cidade com esse nome." : "Escolha na lista.";
                        if (r == null) return;
                        foreach (var l in r) lista.Items.Add(l);
                        if (r.Count > 0) lista.SelectedIndex = 0;
                    }));
                }
                catch (InvalidOperationException) { }   // a janela foi fechada antes da resposta
            });
        }
    }
}
