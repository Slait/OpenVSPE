# Manual do usuário do OpenVSPE

O OpenVSPE liga o sistema de vendas (PDV) às impressoras e balanças da loja. Muitos PDVs, principalmente os antigos ou muito específicos, só sabem mandar impressão pela rede (IP) ou ler o peso da balança por uma porta serial (COM). O OpenVSPE faz a ponte entre esses dois lados e roda em segundo plano, sem ninguém precisar abrir nada.

## O que ele faz

Na impressão, ele recebe os comandos que o PDV manda para um IP e uma porta e entrega direto na impressora USB, em modo RAW, sem depender de driver virtual.

Alguns PDVs perguntam à impressora se ela está online antes de imprimir e travam com timeout ou erro de "String" quando não recebem resposta. O OpenVSPE responde a essas consultas no lugar dela, imitando o comportamento das impressoras Epson e Elgin. Chamamos isso de Fake ACK.

Nas balanças e em outros equipamentos seriais, ele recebe as requisições pela rede e repassa para uma porta COM, física ou virtual.

O programa roda como serviço do Windows. Ele continua funcionando quando o usuário sai da sessão e reinicia sozinho se falhar. A interface abre minimizada perto do relógio quando o Windows inicia.

Dentro do próprio aplicativo há um botão "Testar" que imprime um cupom de teste. Assim dá para saber se o problema está no OpenVSPE ou na configuração do PDV.

## Instalação

A instalação é quase toda automática:

1. Baixe o `.zip` da Release, extraia e copie a pasta inteira para o computador onde a impressora ou a balança está ligada no cabo. O instalador (`OpenVSPE_V*.exe`) precisa das pastas `ui` e `service` ao lado dele.
2. Dê dois cliques no instalador e confirme a permissão de administrador.
3. Clique em "Instalar". O instalador baixa o .NET se precisar, configura o firewall, instala o serviço e cria o atalho que abre o programa junto com o Windows.
4. No final, clique em "Concluir". O aplicativo abre na hora.

Depois disso, sempre que o computador ligar, o ícone do OpenVSPE fica na bandeja do sistema, perto do relógio.

Se alguém fechar o programa, ele abre de novo sozinho em poucos segundos (veja "Reabrir sozinho se fechar" em Configurações). Desde a versão 2.0.14, o instalador também cria a tarefa agendada `\OpenVSPE\Vigia`, que confere a cada minuto se o OpenVSPE está aberto e abre de novo se a tela e o motor tiverem caído juntos. Ela respeita as opções "Abrir junto com o Windows" e "Reabrir sozinho se fechar". O instalador cria ainda a tarefa `\OpenVSPE\ReiniciarSpooler`, usada para destravar a fila de impressão (veja Configurações). Se ele travar sem fechar, rode o `Reabrir_OpenVSPE.bat` da pasta `C:\Program Files (x86)\OpenVSPE\ui`. Ele fecha o que tiver sobrado aberto e abre o OpenVSPE de novo, sempre com uma cópia só.

Para desinstalar, abra o mesmo instalador (`OpenVSPE_V*.exe`) e clique em **Desinstalar**. Ele fecha o programa, apaga os arquivos, os atalhos e a regra do firewall, e pergunta se deve apagar também os canais e os logs. Escolha **Não** se for instalar de novo.

## Como configurar

A tela principal mostra a lista de conexões, que o programa chama de canais.

### Impressora USB (canal Printer)

Use este tipo quando o PDV manda a impressão pela rede e ela precisa sair numa impressora USB, como Elgin, Bematech ou Epson.

1. Clique em "Novo" na barra superior.
2. Preencha o Nome (por exemplo, Impressora Caixa 01).
3. Em Tipo, escolha Printer.
4. No campo NomeImpressora, digite o nome da impressora exatamente como aparece no Windows, em Painel de Controle > Dispositivos e Impressoras (por exemplo, `ELGIN I9` ou `Generic / Text Only`). Se o nome tiver qualquer diferença, a impressão não sai.
5. Em Porta TCP, coloque a porta que o sistema de vendas usa para imprimir. Impressoras de rede costumam usar a 9100.
6. Clique em "Salvar" na janela do canal e depois em "Salvar" de novo na janela principal.

### Balança (canal Serial)

Use este tipo quando a balança está numa porta COM, mas o sistema de vendas procura por ela na rede.

1. Clique em "Novo".
2. Preencha o Nome (por exemplo, Balança Filizola).
3. Em Tipo, escolha Serial.
4. Configure a Porta COM (por exemplo, `COM3`) e os parâmetros BaudRate, DataBits e StopBits conforme o manual da balança.
5. Em Porta TCP, coloque a porta em que o sistema vai se conectar. Ao marcar "É uma Balança?", a porta muda sozinha de 9100 para 8899 (a porta de balança do NetPrint). Se você já tiver digitado outra porta, ela é mantida.
6. Salve.

### No dia a dia

Depois de criar um canal, clique em "Iniciar" (o botão verde da barra superior). Quando o ícone ao lado do canal ficar verde, ele está pronto para receber as requisições. "Parar" desliga o canal.

Para testar uma impressora, selecione-a na lista e clique em "Testar". Um cupom de teste sai na impressora. Se o nome estiver digitado errado, o programa avisa na tela.

O botão "Logs" abre a pasta com tudo o que o OpenVSPE recebeu e processou no dia. É o primeiro lugar para olhar quando algo não funciona.

## Configurações

Abra **Configurações** na barra superior, ao lado de **Salvar**, ou pelo menu do ícone do OpenVSPE na bandeja do sistema.

- **Abrir junto com o Windows** cria ou remove o atalho `OpenVSPE.lnk` da pasta Inicializar do usuário.
- **Reabrir sozinho se fechar** vem ligado por padrão. A tela e o motor religam um ao outro em poucos segundos. Com o vigia ligado, **Sair** mostra um aviso. Para fechar a tela, desmarque a opção, clique em **Salvar** e use **Sair** na bandeja. O motor continua rodando.
- **Avisar se o IP do computador mudar** vem ligado por padrão. Na primeira vez que a tela abre, o OpenVSPE grava o IP do computador. Se esse IP sumir do computador por mais de 15 segundos (e houver outro no lugar), aparece um aviso sempre na frente das outras janelas: "O IP mudou. Chame o suporte.", com o IP de antes e o de agora. O aviso fica aberto até alguém clicar em **Fechar**. Ao fechar, o IP atual passa a ser o IP registrado. Se o IP antigo voltar antes disso, o aviso some sozinho. Uma VPN ou placa de rede extra não dispara o aviso, nem a falta total de rede (cabo solto).
- **Avisar se a impressora estiver offline, sem papel ou travada** vem ligado por padrão. O motor confere a impressora e a fila do Windows a cada 5 segundos. Se um problema durar mais de 15 segundos, aparece um aviso simples, sempre na frente: "A impressora está sem papel.", "A impressora está desligada ou desconectada.", "A impressora está com erro." ou "A impressão travou. Chame o suporte.". O aviso some sozinho quando o problema acaba. Se alguém clicar em **Fechar**, ele só volta se o problema mudar ou acontecer de novo. Na lista de canais, o status da impressora também mostra o problema em laranja. Obs.: "sem papel" e "tampa aberta" só aparecem se o driver da impressora avisar o Windows. Com driver genérico (`Generic / Text Only`), o problema aparece como fila travada.
- **Destravar a fila de impressão sozinho** vem ligado por padrão. Quando um impresso fica parado na fila por mais de 1 minuto, com a impressora sem erro, o OpenVSPE faz isto, nesta ordem (desde a versão 2.0.17):
  1. Mostra o aviso "Aguarde, estou tentando destravar a impressão." e manda o Windows reimprimir (até 2 vezes, com 30 segundos entre cada tentativa), sem apagar nada.
  2. Se continuar travado, reinicia o Spooler do Windows no modo forte: se ele não parar em 20 segundos, fecha o `spoolsv.exe` à força, fecha os processos dos drivers (`PrintIsolationHost.exe`), limpa a fila e liga o Spooler de novo. Depois reenvia os impressos que estavam na fila (cada impresso é reenviado uma vez só).
  3. Se ainda continuar travado, o aviso muda para "A impressão travou. Tire o cabo USB da impressora, espere 5 segundos e coloque de novo.". O OpenVSPE percebe quando a impressora some e volta (se o driver avisar o Windows), espera 10 segundos e manda reimprimir. Se ninguém mexer no cabo, ele segue sozinho depois de 2 minutos. Se ainda precisar, reinicia o Spooler mais uma vez.
  4. Só se nada disso resolver aparece "A impressão travou. Chame o suporte.". Do travamento até esse aviso são uns 5 a 7 minutos.

  Se o Spooler parar, ele é religado no modo forte; se não voltar, aparece o mesmo pedido de reconectar a USB e ele tenta religar mais uma vez antes do aviso do suporte. Todos os avisos de erro da impressora (desligada, sem papel, com erro, travada) também pedem para tirar o cabo USB, esperar 5 segundos e colocar de novo. São no máximo 3 reinícios do Spooler por hora. Tudo fica registrado no log do dia e, para o reinício do Spooler, em `C:\ProgramData\OpenVSPE\logs\spooler-recuperacao.txt`. Impressora desligada ou sem papel não dispara o reinício, porque isso não resolveria e apagaria os impressos.
- **Senha do técnico** protege o acesso a **Configurações**. Digite uma senha e clique em **Salvar** para definir ou trocar. Deixe o campo em branco para manter a senha atual. Para retirá-la, marque **Remover senha** e salve.
- **Reiniciar motor** religa o motor sem reiniciar o Windows.
- **Exportar canais** salva a lista em um arquivo `.json`. **Importar canais** valida o arquivo e pede confirmação antes de substituir os canais atuais. A importação preserva a senha e as demais opções.

## Dúvidas frequentes

### O sistema de vendas mostra "Timeout" ou "Erro de String vazia" ao imprimir

Se o OpenVSPE está aberto e o botão "Testar" funciona, o problema está na configuração do sistema de vendas. Confira se o IP do computador onde o OpenVSPE está e a porta estão corretos, e não deixe opções ou nomes em branco no cadastro da impressora.

### O sistema de vendas diz "conexão recusada" ou parou de imprimir quando o IP do computador mudou

Deixe o campo Interface IP do canal como `0.0.0.0` (é o padrão; o botão **Usar 0.0.0.0** ao lado do campo preenche para você). Assim o OpenVSPE escuta em todas as placas de rede do computador e continua funcionando mesmo que o IP mude. Com `127.0.0.1` ou `localhost`, ele só aceita conexões vindas do próprio computador, e um sistema de vendas em outra máquina recebe "conexão recusada". Se o IP salvo num canal antigo não existir mais no computador, o OpenVSPE passa a escutar em `0.0.0.0` sozinho e registra um aviso no log.

Se o sistema de vendas está em outro computador, ele ainda precisa apontar para o IP deste computador. Para esse IP não mudar, fixe o IP no Windows ou crie uma reserva de DHCP no roteador.

### Cliquei em "Iniciar", mas o status da impressora fica laranja, em "Erro"

Quase sempre o campo NomeImpressora está diferente do nome no Windows. Abra o painel de impressoras e confira os espaços. Se ficar difícil, renomeie a impressora no Windows para algo simples, como `CAIXA1`, e use exatamente esse nome no OpenVSPE.

### Preciso deixar a tela do OpenVSPE aberta?

Não. Ao fechar no X, a janela vai para a bandeja, perto do relógio, e o motor continua rodando. O programa também inicia sozinho com o Windows.

### A impressão travou e o aviso "A impressão travou. Chame o suporte." apareceu

O OpenVSPE já tentou reimprimir, reiniciar o Spooler no modo forte e pedir para reconectar o cabo USB, e não resolveu. Confira se a impressora liga, abra a fila da impressora no Windows e veja se há algum erro, e olhe o log do dia (botão "Logs") e o arquivo `spooler-recuperacao.txt` na mesma pasta. Se a instalação for anterior à versão 2.0.14, reinstale para criar a tarefa que reinicia o Spooler.
