using System.Windows;
using Application = System.Windows.Application;

namespace OpenVSPE.Setup.Localization
{
    /// <summary>
    /// Localização do instalador do OpenVSPE.
    /// Troca o dicionário de recursos mesclado em Application.Resources;
    /// todo texto ligado por DynamicResource é atualizado na hora.
    /// O idioma vem das configurações do programa (channels.json) ou,
    /// na primeira instalação, do padrão (russo).
    /// </summary>
    public static class Loc
    {
        /// <summary>Idioma padrão do instalador (primeira instalação, sem channels.json).</summary>
        public const string Padrao = "ru";

        public sealed record Language(string Code, string DisplayName);

        public static readonly Language[] Suportados =
        {
            new("ru", "Русский"),
            new("en", "English"),
            new("pt", "Português (Brasil)"),
        };

        /// <summary>Idioma em uso no momento.</summary>
        public static string Atual { get; private set; } = Padrao;

        /// <summary>Disparado depois que o idioma mudou.</summary>
        public static event Action? IdiomaMudou;

        private static ResourceDictionary? _dicionario;

        /// <summary>
        /// Aplica o idioma (código "ru", "en" ou "pt"). Código desconhecido cai no padrão.
        /// Chamar no início do OnStartup, antes de criar qualquer janela.
        /// </summary>
        public static void Aplicar(string? codigo)
        {
            if (!Suportados.Any(l => l.Code == codigo))
                codigo = Padrao;

            if (codigo == Atual && _dicionario is not null)
                return;

            var uri = new Uri(
                $"pack://application:,,,/{typeof(Loc).Assembly.GetName()};component/Localization/Strings.{codigo}.xaml",
                UriKind.Absolute);
            var dicionario = new ResourceDictionary { Source = uri };

            var recursos = Application.Current?.Resources;
            if (recursos is not null)
            {
                if (_dicionario is not null)
                    recursos.MergedDictionaries.Remove(_dicionario);
                recursos.MergedDictionaries.Add(dicionario);
            }

            _dicionario = dicionario;
            Atual = codigo!;
            IdiomaMudou?.Invoke();
        }

        /// <summary>Texto traduzido da chave; devolve a própria chave se não encontrada.</summary>
        public static string T(string chave)
        {
            var recursos = Application.Current?.Resources;
            if (recursos is not null && recursos.Contains(chave))
            {
                var valor = recursos[chave];
                if (valor is not null)
                    return valor.ToString() ?? chave;
            }
            return chave;
        }

        /// <summary>Texto traduzido com parâmetros de formatação ({0}, {1}, ...).</summary>
        public static string F(string chave, params object?[] args)
        {
            try
            {
                return string.Format(T(chave), args);
            }
            catch (FormatException)
            {
                return T(chave);
            }
        }
    }
}