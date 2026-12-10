<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/logo-light.png">
  <img src="docs/logo-dark.png" alt="Logo do Elo" width="120">
</picture>

# Elo

**O elo entre você e o cliente, seja qual for o app de acesso remoto.**

Cole o ID (ou o IP) que o cliente mandou, clique em um app e, se não for ele, tente o próximo com um clique.
O Elo aprende qual aplicativo cada cliente usa, organiza as máquinas em abas e guarda o histórico de conexões.

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=for-the-badge&logo=windows&logoColor=white)
![Linux](https://img.shields.io/badge/Linux-x64%20%7C%20ARM64-FCC624?style=for-the-badge&logo=linux&logoColor=black)
![.NET](https://img.shields.io/badge/.NET-8-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![Versão](https://img.shields.io/github/v/release/Eduardo-Alvs/elo?style=for-the-badge&label=vers%C3%A3o&color=7C8CFF)

![AnyDesk](https://img.shields.io/badge/AnyDesk-EF4A41?style=flat-square)
![RustDesk](https://img.shields.io/badge/RustDesk-2F7BFF?style=flat-square)
![TeamViewer](https://img.shields.io/badge/TeamViewer-0A7CC2?style=flat-square)
![RDP](https://img.shields.io/badge/RDP-8B5CF6?style=flat-square)

<br>

<img src="docs/screenshot.png" alt="Tela principal do Elo" width="880">

</div>

---

## ⬇️ Instalar

Escolha o seu sistema e a arquitetura do computador. Os links sempre baixam a **versão mais recente**.

| Arquitetura | Windows | Linux | macOS |
|---|---|---|---|
| **x86-64** (64 bits) | [Instalador](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Setup-x64.exe) · [EXE portátil](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Portable-x64.exe) | [AppImage](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Linux-x64.AppImage) · [.deb](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Linux-x64.deb) · [.tar.gz](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Linux-x64.tar.gz) | em breve |
| **ARM64** | [Instalador](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Setup-arm64.exe) · [EXE portátil](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Portable-arm64.exe) | [AppImage](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Linux-arm64.AppImage) · [.deb](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Linux-arm64.deb) · [.tar.gz](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Linux-arm64.tar.gz) | em breve |
| **x86-32** (32 bits) | [Instalador](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Setup-x86.exe) · [EXE portátil](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Portable-x86.exe) | | |

> [!TIP]
> **Não sabe qual escolher?** Quase todo computador com Windows é **x86-64 (64 bits)**.
> Para conferir: *Configurações → Sistema → Sobre → Tipo de sistema*.
>
> **Instalador** abre um assistente, cria os atalhos e não pede administrador.
> **EXE portátil** roda direto, sem instalar (bom para pendrive).
>
> **Linux:** `.deb` para Ubuntu, Debian e Mint; **AppImage** roda em qualquer distribuição (dê permissão de execução e abra);
> `.tar.gz` para instalar manualmente.

> [!NOTE]
> O instalador não tem assinatura digital. Se o Windows mostrar *"O Windows protegeu o computador"*,
> clique em **Mais informações → Executar assim mesmo**.

**Requisitos:** Windows 10 ou 11. O Elo não substitui o AnyDesk, o RustDesk ou o TeamViewer: ele abre a sessão neles.
Se faltar algum, o instalador oferece instalar na hora. O RDP já vem no Windows.

<div align="center">
<img src="docs/instalador.png" alt="Assistente de instalação do Elo oferecendo AnyDesk, RustDesk e TeamViewer" width="620">
</div>

O assistente pergunta quais aplicativos de acesso remoto instalar e baixa cada um pelo **winget**, o gerenciador oficial do Windows,
direto do fabricante. Os que já estão no computador aparecem como *Instalado*. Para desinstalar o Elo:
*Configurações → Aplicativos → Elo*. O histórico continua guardado.

<details>
<summary>Instalação silenciosa (para TI)</summary>

```powershell
Elo-Setup-x64.exe --silent [--no-desktop] [--apps anydesk,rustdesk,teamviewer]
```

</details>

### 🐧 Linux

```bash
# Ubuntu, Debian, Mint
sudo apt install ./Elo-Linux-x64.deb

# Qualquer distribuição
chmod +x Elo-Linux-x64.AppImage && ./Elo-Linux-x64.AppImage
```

<div align="center">
<img src="docs/screenshot-linux.png" alt="Elo rodando no Linux" width="760">
</div>

- O visual e as funções são os mesmos do Windows: abas, lista ou blocos, importar/exportar lista e histórico.
- **AnyDesk** e **RustDesk** (inclusive pelo Flatpak) abrem a sessão direto no ID.
- **TeamViewer:** a versão Linux não tem um comando oficial para conectar por ID. O Elo abre o TeamViewer e já deixa o ID copiado para colar.
- **RDP:** usa o **Remmina** (`sudo apt install remmina`) ou o FreeRDP, se estiver instalado.
- Os dados ficam em `~/.config/elo/`. A lista exportada no Windows pode ser importada no Linux, e vice-versa.

## 🔄 Importador: traga o que já está no AnyDesk e no RustDesk

Já conectou em dezenas de clientes antes de usar o Elo? O **Importador** procura neste computador as máquinas
em que você já entrou pelo **AnyDesk** e pelo **RustDesk** e coloca todas no Elo de uma vez.

| Arquitetura | Windows | Linux |
|---|---|---|
| **x86-64** (64 bits) | [Elo-Importador-x64.exe](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Importador-x64.exe) | [Elo-Importador-Linux-x64.AppImage](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Importador-Linux-x64.AppImage) |
| **ARM64** | [Elo-Importador-arm64.exe](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Importador-arm64.exe) | [Elo-Importador-Linux-arm64.AppImage](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Importador-Linux-arm64.AppImage) |
| **x86-32** (32 bits) | [Elo-Importador-x86.exe](https://github.com/Eduardo-Alvs/elo/releases/latest/download/Elo-Importador-x86.exe) | |

Não precisa baixar se o Elo já estiver instalado. Ele também abre por estes caminhos:
- **Pelo Elo:** botão **⇅** → *Importar do AnyDesk e RustDesk*.
- **Windows:** atalho **Elo Importador** no Menu Iniciar.
- **Linux:** atalho **Elo Importador** no menu de aplicativos (pacote `.deb`) ou o comando `elo --importar`.

<div align="center">
<img src="docs/importador.png" alt="Importador perguntando se a importação é tudo de uma vez ou por cliente" width="760">
</div>

**Como funciona:**
1. **Procurar:** mostra quantas máquinas achou em cada aplicativo e quantas já estão no Elo. Essas ficam de fora, a não ser que você peça para incluir.
2. **Como importar:**
   - **Tudo de uma vez:** todas vão para a aba **Organizar** (o nome pode ser trocado). Depois, no Elo, você renomeia e move cada máquina para a aba do cliente.
   - **Por cliente:** você separa na hora. Use **+ Criar cliente** para criar os clientes antes (ex.: *Santa Maria*), marque as máquinas e clique no cliente, ou escreva o nome e clique em *Definir cliente*. Cada cliente vira uma aba. Os nomes das máquinas também podem ser editados na lista, e as que ficarem sem cliente podem ir para *Organizar*.
3. **Concluído:** mostra quantas máquinas entraram em cada aba.

<div align="center">
<img src="docs/importador-clientes.png" alt="Importador separando as máquinas por cliente" width="760">
</div>

**De onde vêm os dados:**

| | Windows | Linux | O que traz |
|---|---|---|---|
| **RustDesk** | `%APPDATA%\RustDesk\config\peers` | `~/.config/rustdesk/peers` (e Flatpak) | ID, apelido ou nome do computador, sistema e data do último acesso |
| **AnyDesk** | `%APPDATA%\AnyDesk\user.conf` | `~/.anydesk/user.conf` | ID e, quando há, a data do último acesso (do log do AnyDesk) |

- **Só lê.** Nada é alterado no AnyDesk nem no RustDesk, e **nenhuma senha é copiada**.
- **O AnyDesk guarda só os IDs**, sem o nome das máquinas. Dê os nomes no modo *Por cliente* ou depois, no Elo.
- **Máquinas que já estão no Elo não são duplicadas.** Se você incluí-las, elas só ganham o nome (se não tinham), a aba e a data mais recente.
- **Se o Elo estiver aberto,** o Importador pede para fechá-lo antes de gravar, para não perder nada.

## 💡 O problema

O suporte remoto do dia a dia usa **AnyDesk**, **RustDesk** e **TeamViewer**, e o cliente quase nunca diz qual deles está mandando.
O resultado é tentar o ID no app errado, perder tempo e ter que perguntar de novo.

## ✨ O que o Elo faz

| | |
|---|---|
| 🔌 **Conexão em um clique** | Abre a sessão direto no AnyDesk, RustDesk, TeamViewer ou RDP. |
| 🔁 **"Não era esse? Tenta o próximo"** | Depois de conectar, o app pergunta se funcionou. Se não, o mesmo ID vai para o próximo aplicativo instalado. |
| 🧠 **Aprende qual app cada cliente usa** | Ao confirmar a conexão, o acesso fica marcado com ✓ e, da próxima vez, o app certo já aparece como **recomendado**. |
| 🏢 **Todas as abas** | A aba inicial lista todos os seus clientes, com quantas máquinas cada um tem, o último acesso e os apps usados. Um clique abre o cliente. |
| ↩️ **Voltar e avançar** | As setas **‹** e **›** ao lado do título voltam para a aba anterior e avançam de novo, como no navegador. Também funcionam `Alt+←`, `Alt+→` e os botões laterais do mouse. |
| 🗂️ **Abas por cliente** | Clique no título (**Todas as abas ▾**) para trocar entre *Todas as abas*, *Histórico de conexões* e os clientes, e no **+** ao lado para criar uma nova, como *Padaria Central*. Conectou com a aba aberta? A máquina entra nela. |
| 🏬 **Filiais dentro do cliente** | Uma empresa com várias lojas? Dentro da aba, crie **filiais** (ex.: *Centro*, *Bairro Alto*) no **+ Filial** e filtre com um clique. *Todas* mostra tudo, cada máquina com a etiqueta da filial. Conectou com a filial aberta? A máquina entra nela. Clique de novo na filial para renomear ou excluir. |
| 🖼️ **Logo de cada cliente** | Personalize cada aba com a **logo do cliente** (PNG, JPG…), uma **cor** e **letras** próprias. Abra a aba e clique no ✏️ ao lado do título. A logo aparece no título, na lista de abas e em *Todas as abas*. |
| 🪪 **Vários IDs na mesma máquina** | O PDV tem AnyDesk **e** RustDesk? Guarde os dois no mesmo perfil. No histórico, cada ID aparece com o logo do app: **clique nele para trocar** o ID em uso. O "tentar o próximo" já usa o ID certo de cada app. |
| 🔐 **Senha por ID** | Cada ID pode ter a sua senha, **guardada criptografada** no computador (AES, chave protegida pelo Windows; no Linux, só o seu usuário lê). Ao conectar, o Elo preenche sozinho. Conectou com uma senha digitada? Ela fica salva para a próxima. |
| 📦 **Compartilhar abas** | Exporte uma aba, uma filial ou todas num pacote **`.elo`** com a **logo**, a cor, as filiais e, se quiser, as **senhas protegidas por uma senha do pacote**. O colega importa pelo menu ou **arrastando o arquivo para a janela**. |
| 🎨 **Logos oficiais** | Cada acesso mostra o logo do AnyDesk, RustDesk ou TeamViewer, lido do próprio programa instalado, e o RDP aparece com o logo do Windows. |
| 🧱 **Lista ou blocos** | Veja os acessos em lista detalhada, blocos grandes (cartões com a cor do app) ou blocos pequenos. |
| ↕️ **Ordenar** | Por mais recentes, nome, aplicativo ou mais acessados. A escolha fica salva. |
| 🔎 **Busca em todas as abas** | Procure por nome, ID, IP, aplicativo, aba ou filial, e veja de que aba vem cada resultado. |
| ✏️ **Edição rápida** | O botão ✎ (ou o ⋮ nos blocos) abre um balão para renomear, definir os IDs e senhas de cada app e trocar a aba e a filial, sem sair da lista. |
| 🔄 **Importador** | Traz as máquinas já acessadas pelo AnyDesk e pelo RustDesk neste computador, tudo numa aba *Organizar* ou separadas por cliente ([veja acima](#-importador-traga-o-que-já-está-no-anydesk-e-no-rustdesk)). |
| 📥 **Importar lista** | Traga dezenas de acessos de uma planilha `.csv` ou de um pacote `.elo` de uma vez (veja abaixo). |
| 🖧 **Detecta IP para RDP** | Colou `192.168.0.10` ou `servidor.empresa.local`? O RDP é recomendado automaticamente. |
| 📋 **Detecta ID copiado** | Se houver um ID na área de transferência, ele é sugerido assim que o app abre. |
| 🔑 **Senha na hora** | O campo de senha da tela inicial serve para um acesso avulso; ela só é guardada se você confirmar que conectou. |
| ⌨️ **Atalhos** | `Enter` recomendado · `F2` AnyDesk · `F3` RustDesk · `F4` TeamViewer · `F5` RDP · `Esc` fecha o aviso. |

<div align="center">
<img src="docs/filiais.png" alt="Aba Bom Preço com as filiais Centro, Bairro Alto e Shopping Norte" width="880">
<br><br>
<img src="docs/perfil-ids.png" alt="Balão Editar acesso com os IDs e senhas de cada app, a aba e a filial" width="330">
&nbsp;&nbsp;
<img src="docs/editar-aba.png" alt="Balão Editar aba com logo, letras e cor" width="330">
<br><br>
<img src="docs/screenshot-blocos.png" alt="Acessos em blocos grandes e em blocos pequenos" width="880">
</div>

## 📥 Importar e exportar

No botão **⇅** ao lado da busca:

- **Importar lista**: lê um pacote `.elo` ou uma planilha `.csv`. Também dá para **arrastar o arquivo para a janela** do Elo.
- **Exportar lista**: com uma aba aberta, escolha **só essa aba**, **só a filial aberta** ou **todas**. Salve como:
  - **Pacote `.elo`**: lista + logo, cor, letras e filiais das abas. Se houver senhas salvas, o Elo pergunta se elas vão junto, **protegidas por uma senha do pacote** (PBKDF2 + AES-GCM). Passe essa senha ao colega por outro meio, não junto do arquivo.
  - **Planilha `.csv`**: só a lista, para abrir no Excel. **Nunca leva senhas.**
- **Baixar modelo de planilha**: gera um `.csv` de exemplo. Também está em [`docs/modelo-importacao.csv`](docs/modelo-importacao.csv).

A planilha abre no Excel ou no Google Planilhas. Uma máquina com mais de um app fica **numa linha só**:

| aba | filial | nome | id | aplicativo | anydesk | rustdesk | teamviewer | rdp |
|---|---|---|---|---|---|---|---|---|
| Padaria Central | Centro | Caixa 1 | 123456789 | AnyDesk | | | | |
| Padaria Central | Centro | Caixa 2 | | | 223344556 | 987654321 | | |
| Padaria Central | Bairro Alto | Caixa 1 | | | 334455667 | 876543210 | | |
| Clínica Bem Estar | | Recepção | 1405228931 | TeamViewer | | | | |
| Clínica Bem Estar | | Servidor | 192.168.0.50 | RDP | | | | |
| | | Cliente sem aba | 555666777 | | | | | |

- **Cada linha precisa de um ID**: na coluna `id` (com o `aplicativo` ao lado) ou nas colunas de cada app (`anydesk`, `rustdesk`, `teamviewer`, `rdp`). As colunas que você não usar podem ser apagadas.
- **Senhas (opcional):** colunas `senha anydesk`, `senha rustdesk`, `senha teamviewer` (ou só `senha`, para o app da coluna `aplicativo`). Ao importar, elas são criptografadas; depois apague a planilha.
- **Filial (opcional):** a coluna `filial` separa as máquinas da aba por loja ou unidade. Filiais novas são criadas; reimportar com outra filial move a máquina.
- Sem `aba`, o acesso fica só no Histórico. Sem `aplicativo`, o Elo escolhe (RDP para IPs).
- **Abas** que ainda não existem são criadas. Máquinas que já estão no Elo (por qualquer um dos IDs) são atualizadas, não duplicadas.
- Aceita separador `;` ou `,` e arquivos salvos pelo Excel em UTF-8 ou no formato antigo. Planilhas no formato antigo (`aba;nome;id;aplicativo`, sem `filial`) continuam funcionando.
- Linhas com problema são listadas com o número da linha; as demais são importadas normalmente.

## 🛠️ Como funciona por dentro

O Elo chama os clientes oficiais pela linha de comando:

```text
AnyDesk.exe    <ID> [--with-password]          # senha enviada por stdin
rustdesk.exe   --connect <ID> [--password <senha>]
TeamViewer.exe -i <ID> [--Password <senha>]
mstsc.exe      /v:<IP ou nome>                 # usuário e senha na janela do Windows
```

Os logos do AnyDesk, RustDesk e TeamViewer são lidos do ícone dos executáveis instalados (nenhum logo de terceiros vem no Elo). Se um deles não estiver instalado, aparece a inicial na cor do app.

Os dados ficam só no computador, em `%APPDATA%\AcessoRemoto\` (Windows) ou `~/.config/elo/` (Linux):

| Arquivo | Conteúdo |
|---|---|
| `historico.json` | Acessos: nome, ID, aba, aplicativo, confirmação e data do último acesso |
| `config.json` | Abas e filiais criadas e caminho dos executáveis do AnyDesk, RustDesk e TeamViewer |

Opções de linha de comando:

| Opção | Para quê |
|---|---|
| `--data <pasta>` | Usa outra pasta de dados (ex.: levar o histórico num pendrive junto do EXE portátil) |
| `--no-activate` | Abre sem tomar o foco do teclado (ex.: iniciar junto com o Windows) |
| `--install` | Abre o assistente de instalação (o mesmo do `Elo-Setup-*.exe`) |
| `--importar` | Abre o Importador (o mesmo do `Elo-Importador-*.exe`) |
| `--uninstall` | Remove o Elo, os atalhos e o registro. O histórico é mantido |

## 🧑‍💻 Compilando a partir do código

Pré-requisito: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# Gera em dist\ o instalador, o executável portátil e o Importador para x64, x86 e ARM64
powershell -ExecutionPolicy Bypass -File build.ps1 -Version 1.7.1

# Só uma arquitetura
powershell -ExecutionPolicy Bypass -File build.ps1 -Arch x64

# Linux: compila no Windows e empacota no WSL (AppImage, .deb e .tar.gz para x64 e ARM64)
powershell -ExecutionPolicy Bypass -File build-linux.ps1 -Version 1.7.1
```

```text
├── src/AcessoRemoto/        App WPF (.NET 8)
│   ├── Models/              Acessos, abas e configurações
│   ├── Services/            Apps remotos, instalação, armazenamento, CSV, Importador e formatação de ID/IP
│   ├── App.xaml             Tema escuro e estilos
│   ├── MainWindow.xaml      Interface principal
│   ├── SetupWindow.xaml     Assistente de instalação
│   └── ImporterWindow.xaml  Importador do AnyDesk e do RustDesk
├── src/Elo.Linux/           App Linux (Avalonia), reaproveita modelos, CSV e armazenamento do app Windows
├── packaging/linux/         Atalho .desktop, ícone e script dos pacotes Linux
├── docs/                    Logo, capturas de tela e modelo de planilha
├── build.ps1                Build Windows (instalador, portátil e Importador)
└── build-linux.ps1          Build Linux (AppImage, .deb, .tar.gz e Importador)
```

---

<div align="center">
<sub>AnyDesk, RustDesk e TeamViewer são marcas de seus respectivos proprietários. Este projeto não tem vínculo com eles.</sub>
</div>
