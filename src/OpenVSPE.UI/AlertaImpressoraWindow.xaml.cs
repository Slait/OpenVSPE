using System.Windows;
using System.Windows.Media;
using OpenVSPE.Core.Impressora;
using OpenVSPE.UI.Localization;

namespace OpenVSPE.UI
{
    /// <summary>
    /// Aviso simples, sempre na frente, de que a impressora está com problema.
    /// Fecha sozinho quando o problema some; se alguém fechar, só volta se o problema mudar.
    /// </summary>
    public partial class AlertaImpressoraWindow : Window
    {
        private string _canal = string.Empty;
        private string _nomeImpressora = string.Empty;
        private ProblemaImpressora _problema;

        public AlertaImpressoraWindow()
        {
            InitializeComponent();

            // Se o idioma mudar com o aviso aberto, repete o Mostrar no novo idioma.
            Loc.IdiomaMudou += ReaplicarIdioma;
            Closed += (s, e) => Loc.IdiomaMudou -= ReaplicarIdioma;
        }

        public string Canal { get; private set; } = string.Empty;
        public ProblemaImpressora Problema { get; private set; }

        public void Mostrar(string canal, ProblemaImpressora problema, string nomeImpressora)
        {
            _canal = canal;
            _nomeImpressora = nomeImpressora;
            _problema = problema;
            Canal = canal;
            Problema = problema;

            txtTitulo.Text = ImpressoraTextos.Titulo(problema);
            // "Aguarde" não é erro do operador: título em azul. Os outros avisos ficam em vermelho.
            txtTitulo.Foreground = new SolidColorBrush(problema == ProblemaImpressora.Destravando
                ? System.Windows.Media.Color.FromRgb(0x1F, 0x5F, 0xA8)
                : System.Windows.Media.Color.FromRgb(0xB0, 0x00, 0x20));
            txtDetalhe.Text = ImpressoraTextos.Detalhe(problema);
            txtImpressora.Text = string.IsNullOrWhiteSpace(nomeImpressora)
                ? string.Empty
                : Loc.F("PrDlg.PrinterLabel", nomeImpressora);
        }

        private void ReaplicarIdioma()
        {
            if (!string.IsNullOrEmpty(_canal))
                Mostrar(_canal, _problema, _nomeImpressora);
        }

        private void btnFechar_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}