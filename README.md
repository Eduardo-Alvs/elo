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

## 💡 O problema

O suporte remoto do dia a dia usa **AnyDesk**, **RustDesk** e **TeamViewer**, e o cliente quase nunca diz qual deles está mandando.
O resultado é tentar o ID no app errado, perder tempo e ter que perguntar de novo.

## ✨ O que o Elo faz

| | |
|---|---|
| 🔌 **Conexão em um clique** | Abre a sessão direto no AnyDesk, RustDesk, TeamViewer ou RDP. |
| 🔁 **"Não era esse? Tenta o próximo"** | Depois de conectar, o app pergunta se funcionou. Se não, o mesmo ID vai para o próximo aplicativo instalado. |
| 🧠 **Aprende qual app cada cliente usa** | Ao confirmar a conexão, o acesso fica marcado com ✓ e, da próxima vez, o app certo já aparece como **recomendado**. |
| 🗂️ **Abas por cliente** | Clique no título (**Histórico de conexões ▾**) para trocar de aba e no **+** ao lado para criar uma nova, como *Padaria Central*. Conectou com a aba aberta? A máquina entra nela. |
| 🎨 **Logos oficiais** | Cada acesso mostra o logo do AnyDesk, RustDesk ou TeamViewer, lido do próprio programa instalado, e o RDP aparece com o logo do Windows. |
| 🧱 **Lista ou blocos** | Veja os acessos em lista detalhada, blocos grandes (cartões com a cor do app) ou blocos pequenos. |
| ↕️ **Ordenar** | Por mais recentes, nome, aplicativo ou mais acessados. A escolha fica salva. |
| 🔎 **Busca em todas as abas** | Procure por nome, ID, IP, aplicativo ou aba, e veja de que aba vem cada resultado. |
| ✏️ **Edição rápida** | O botão ✎ (ou o ⋮ nos blocos) abre um balão para renomear o acesso e trocar a aba, sem sair da lista. |
| 📥 **Importar lista** | Traga dezenas de acessos de uma planilha `.csv` de uma vez (veja abaixo). |
| 🖧 **Detecta IP para RDP** | Colou `192.168.0.10` ou `servidor.empresa.local`? O RDP é recomendado automaticamente. |
| 📋 **Detecta ID copiado** | Se houver um ID na área de transferência, ele é sugerido assim que o app abre. |
| 🔑 **Senha opcional** | Para clientes com acesso não supervisionado. A senha **nunca é gravada**. |
| ⌨️ **Atalhos** | `Enter` recomendado · `F2` AnyDesk · `F3` RustDesk · `F4` TeamViewer · `F5` RDP · `Esc` fecha o aviso. |

<div align="center">
<img src="docs/screenshot-blocos.png" alt="Acessos em blocos grandes e em blocos pequenos" width="880">
</div>

## 📥 Importar lista de acessos

No botão **⇅** ao lado da busca:

- **Baixar modelo de planilha**: gera um `.csv` de exemplo. Também está em [`docs/modelo-importacao.csv`](docs/modelo-importacao.csv).
- **Importar lista**: lê a planilha preenchida.
- **Exportar lista**: salva todos os acessos no mesmo formato, para backup ou para passar a um colega.

O formato é uma tabela simples, que abre no Excel ou no Google Planilhas:

| aba | nome | id | aplicativo |
|---|---|---|---|
| Padaria Central | Caixa 1 | 123456789 | AnyDesk |
| Padaria Central | Escritório | 987654321 | RustDesk |
| Clínica Bem Estar | Recepção | 1405228931 | TeamViewer |
| Clínica Bem Estar | Servidor | 192.168.0.50 | RDP |
| | Cliente sem aba | 555666777 | |

- **Só o `id` é obrigatório.** Sem `aba`, o acesso fica só no Histórico. Sem `aplicativo`, o Elo escolhe (RDP para IPs).
- **Aplicativos aceitos:** `AnyDesk`, `RustDesk`, `TeamViewer`, `RDP` (maiúsculas e minúsculas tanto faz).
- **Abas** que ainda não existem são criadas. **IDs** que já estão no Elo são atualizados, não duplicados.
- Aceita separador `;` ou `,` e arquivos salvos pelo Excel em UTF-8 ou no formato antigo.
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
| `config.json` | Abas criadas e caminho dos executáveis do AnyDesk, RustDesk e TeamViewer |

Opções de linha de comando:

| Opção | Para quê |
|---|---|
| `--data <pasta>` | Usa outra pasta de dados (ex.: levar o histórico num pendrive junto do EXE portátil) |
| `--no-activate` | Abre sem tomar o foco do teclado (ex.: iniciar junto com o Windows) |
| `--install` | Abre o assistente de instalação (o mesmo do `Elo-Setup-*.exe`) |
| `--uninstall` | Remove o Elo, os atalhos e o registro. O histórico é mantido |

## 🧑‍💻 Compilando a partir do código

Pré-requisito: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# Gera em dist\ o instalador e o executável portátil para x64, x86 e ARM64
powershell -ExecutionPolicy Bypass -File build.ps1 -Version 1.4.0

# Só uma arquitetura
powershell -ExecutionPolicy Bypass -File build.ps1 -Arch x64

# Linux: compila no Windows e empacota no WSL (AppImage, .deb e .tar.gz para x64 e ARM64)
powershell -ExecutionPolicy Bypass -File build-linux.ps1 -Version 1.4.0
```

```text
├── src/AcessoRemoto/        App WPF (.NET 8)
│   ├── Models/              Acessos, abas e configurações
│   ├── Services/            Apps remotos, instalação, armazenamento, CSV e formatação de ID/IP
│   ├── App.xaml             Tema escuro e estilos
│   ├── MainWindow.xaml      Interface principal
│   └── SetupWindow.xaml     Assistente de instalação
├── src/Elo.Linux/           App Linux (Avalonia), reaproveita modelos, CSV e armazenamento do app Windows
├── packaging/linux/         Atalho .desktop, ícone e script dos pacotes Linux
├── docs/                    Logo, capturas de tela e modelo de planilha
├── build.ps1                Build Windows (instalador e portátil)
└── build-linux.ps1          Build Linux (AppImage, .deb, .tar.gz)
```

---

<div align="center">
<sub>AnyDesk, RustDesk e TeamViewer são marcas de seus respectivos proprietários. Este projeto não tem vínculo com eles.</sub>
</div>
