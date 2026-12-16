using System.Net;
using OpenVSPE.Core.Localization;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OpenVSPE.Core.Networking
{
    /// <summary>
    /// Interpreta o campo "Interface IP" dos canais.
    ///
    /// O padrão é "0.0.0.0" (todas as interfaces): o canal aceita conexões
    /// em qualquer IP do PC, então não precisa ser reconfigurado quando o IP
    /// local muda. "localhost"/"127.0.0.1" só aceitam conexões vindas do próprio PC.
    /// </summary>
    public static class IpEscuta
    {
        /// <summary>Valor gravado quando o canal deve escutar em todas as interfaces.</summary>
        public const string TodasInterfaces = "0.0.0.0";

        private static readonly string[] AliasesTodas = { "", "*", "0.0.0.0", "todas", "todos", "any" };

        /// <summary>
        /// Normaliza o texto digitado pelo usuário: vazio, "*" ou "todas" viram "0.0.0.0";
        /// "localhost" vira "127.0.0.1". Outros valores são devolvidos sem espaços.
        /// </summary>
        public static string Normalizar(string? texto)
        {
            var t = (texto ?? "").Trim();
            if (AliasesTodas.Contains(t, StringComparer.OrdinalIgnoreCase))
                return TodasInterfaces;
            if (t.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                return IPAddress.Loopback.ToString();
            return t;
        }

        /// <summary>
        /// Verdadeiro se o texto é um IP de escuta aceitável (inclui os apelidos de <see cref="Normalizar"/>).
        /// </summary>
        public static bool EhValido(string? texto) => IPAddress.TryParse(Normalizar(texto), out _);

        /// <summary>
        /// Converte o IP configurado no endereço usado pelo TcpListener.
        /// Se o IP for inválido ou não existir mais neste PC (ex.: o DHCP trocou o IP),
        /// escuta em todas as interfaces e devolve o motivo em <paramref name="aviso"/>,
        /// em vez de o canal falhar ao iniciar.
        /// </summary>
        public static IPAddress Resolver(string? texto, out string? aviso)
            => Resolver(texto, IpsLocais, out aviso);

        /// <summary>Versão testável: recebe a função que lista os IPs do PC.</summary>
        public static IPAddress Resolver(string? texto, Func<IEnumerable<IPAddress>> ipsLocais, out string? aviso)
        {
            aviso = null;
            var normalizado = Normalizar(texto);

            if (!IPAddress.TryParse(normalizado, out var ip))
            {
                aviso = LogLoc.F("Srv.IpInvalido", texto, TodasInterfaces);
                return IPAddress.Any;
            }

            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(ip))
                return ip;

            bool existe;
            try
            {
                existe = ipsLocais().Any(local => local.Equals(ip));
            }
            catch
            {
                // Se não der para listar as placas de rede, tenta usar o IP configurado mesmo.
                return ip;
            }

            if (!existe)
            {
                aviso = LogLoc.F("Srv.IpNaoExiste", ip, TodasInterfaces);
                return IPAddress.Any;
            }

            return ip;
        }

        private static IEnumerable<IPAddress> IpsLocais()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
                .Select(u => u.Address)
                .Where(a => a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                .ToList();
        }
    }
}
