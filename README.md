<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/logo-light.png">
  <img src="docs/logo-dark.png" alt="Logo" width="120">
</picture>

# Acesso Remoto

**Um só lugar para conectar nos seus clientes: AnyDesk, RustDesk, TeamViewer ou Área de Trabalho Remota (RDP).**

Cole o ID (ou o IP) que o cliente mandou, clique em um app e, se não for ele, tente o próximo com um clique.
O sistema aprende qual aplicativo cada cliente usa e guarda o histórico dos últimos acessos.

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=for-the-badge&logo=windows&logoColor=white)
![.NET](https://img.shields.io/badge/.NET-8-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![WPF](https://img.shields.io/badge/UI-WPF-2F7BFF?style=for-the-badge)
![Instalador](https://img.shields.io/badge/instalador-MSI-EF4A41?style=for-the-badge)

![AnyDesk](https://img.shields.io/badge/AnyDesk-EF4A41?style=flat-square)
![RustDesk](https://img.shields.io/badge/RustDesk-2F7BFF?style=flat-square)
![TeamViewer](https://img.shields.io/badge/TeamViewer-0A7CC2?style=flat-square)
![RDP](https://img.shields.io/badge/RDP-8B5CF6?style=flat-square)

<br>

<img src="docs/screenshot.png" alt="Tela principal do Acesso Remoto" width="880">

</div>

---

## 💡 O problema

O suporte remoto do dia a dia usa **AnyDesk**, **RustDesk** e **TeamViewer**, e o cliente quase nunca diz qual deles está mandando.
O resultado é tentar o ID no app errado, perder tempo e ter que perguntar de novo.

## ✨ O que o Acesso Remoto faz

| | |
|---|---|
| 🔌 **Conexão em um clique** | Abre a sessão direto no AnyDesk, RustDesk, TeamViewer ou RDP. |
| 🔁 **"Não era esse? Tenta o próximo"** | Depois de conectar, o app pergunta se funcionou. Se não, o mesmo ID vai para o próximo aplicativo instalado, num clique. |
| 🖧 **Detecta IP para RDP** | Colou um IP ou nome de rede (ex.: `192.168.0.10`, `servidor.empresa.local`)? O RDP é recomendado automaticamente. |
| 🧠 **Aprende qual app cada cliente usa** | Ao confirmar a conexão, o cliente fica marcado com ✓ e, da próxima vez, o app certo já aparece como **recomendado**. |
| 🕘 **Histórico de acessos** | Nome, ID, aplicativo, data do último acesso e número de conexões, com busca por nome ou ID. |
| 📋 **Detecta ID copiado** | Se houver um ID na área de transferência, ele é sugerido assim que o app abre. |
| 🔑 **Senha opcional** | Para clientes com acesso não supervisionado (AnyDesk, RustDesk, TeamViewer). A senha **nunca é gravada**. |
| ⌨️ **Atalhos** | `Enter` recomendado · `F2` AnyDesk · `F3` RustDesk · `F4` TeamViewer · `F5` RDP · `Esc` fecha o aviso. |
| 🔎 **Localiza os apps sozinho** | Encontra os apps instalados, abertos ou na pasta Downloads (versão portátil). O RDP já vem no Windows. |

<div align="center">
<img src="docs/screenshot-vazio.png" alt="Primeiro uso" width="720">
</div>

## 📦 Instalação

1. Baixe o **`AcessoRemoto-Setup.msi`** na página de [Releases](../../releases).
2. Dê dois cliques e siga o assistente. **Não precisa de administrador**: a instalação é só para o seu usuário.
3. Pronto: o atalho fica na Área de Trabalho e no Menu Iniciar.

> [!NOTE]
> O instalador não tem assinatura digital. Se o Windows mostrar *"O Windows protegeu o computador"*,
> clique em **Mais informações → Executar assim mesmo**.

**Requisitos:** Windows 10 ou 11 (64 bits) e ao menos um dos apps (AnyDesk, RustDesk ou TeamViewer) instalado. O RDP já vem no Windows.
O Acesso Remoto não substitui esses aplicativos: ele abre a sessão neles.

## 🛠️ Como funciona por dentro

O app chama os clientes oficiais pela linha de comando:

```text
AnyDesk.exe    <ID> [--with-password]          # senha enviada por stdin
rustdesk.exe   --connect <ID> [--password <senha>]
TeamViewer.exe -i <ID> [--Password <senha>]
mstsc.exe      /v:<IP ou nome>                 # usuário e senha na janela do Windows
```

Os dados ficam só no computador, em `%APPDATA%\AcessoRemoto\`:

| Arquivo | Conteúdo |
|---|---|
| `historico.json` | Clientes, IDs, aplicativo usado, confirmação e data do último acesso |
| `config.json` | Caminho dos executáveis do AnyDesk, RustDesk e TeamViewer |

## 🧑‍💻 Compilando a partir do código

Pré-requisito: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# Gera dist\AcessoRemoto.exe (arquivo único, não precisa de .NET instalado)
# e dist\AcessoRemoto-Setup.msi
powershell -ExecutionPolicy Bypass -File build.ps1 -Version 1.1.0
```

```text
├── src/AcessoRemoto/        App WPF (.NET 8)
│   ├── Models/              Histórico e configurações
│   ├── Services/            Abertura dos apps remotos, armazenamento e formatação de ID/IP
│   ├── App.xaml             Tema escuro e estilos
│   └── MainWindow.xaml      Interface principal
├── installer/               Instalador MSI (WiX Toolset 5)
├── docs/                    Logo e capturas de tela
└── build.ps1                Build do executável e do instalador
```

---

<div align="center">
<sub>AnyDesk, RustDesk e TeamViewer são marcas de seus respectivos proprietários. Este projeto não tem vínculo com eles.</sub>
</div>
