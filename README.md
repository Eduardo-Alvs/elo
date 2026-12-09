<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/logo-light.png">
  <img src="docs/logo-dark.png" alt="Logo" width="120">
</picture>

# Acesso Remoto

**Um só lugar para conectar nos seus clientes, seja pelo AnyDesk ou pelo RustDesk.**

Cole o ID que o cliente mandou, clique em um app e, se não for ele, tente o outro com um clique.
O sistema aprende qual aplicativo cada cliente usa e guarda o histórico dos últimos acessos.

![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=for-the-badge&logo=windows&logoColor=white)
![.NET](https://img.shields.io/badge/.NET-8-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![WPF](https://img.shields.io/badge/UI-WPF-2F7BFF?style=for-the-badge)
![Instalador](https://img.shields.io/badge/instalador-MSI-EF4A41?style=for-the-badge)

<br>

<img src="docs/screenshot.png" alt="Tela principal do Acesso Remoto" width="880">

</div>

---

## 💡 O problema

O suporte remoto do dia a dia usa **AnyDesk** e **RustDesk**, e o cliente quase nunca diz qual dos dois está mandando.
O resultado é tentar o ID no app errado, perder tempo e ter que perguntar de novo.

## ✨ O que o Acesso Remoto faz

| | |
|---|---|
| 🔌 **Conexão em um clique** | Abre a sessão direto no AnyDesk ou no RustDesk com o ID informado. |
| 🔁 **"Não era esse? Tenta o outro"** | Depois de conectar, o app pergunta se funcionou. Se não, o mesmo ID vai para o outro aplicativo num clique. |
| 🧠 **Aprende qual app cada cliente usa** | Ao confirmar a conexão, o cliente fica marcado com ✓ e, da próxima vez, o app certo já aparece como **recomendado**. |
| 🕘 **Histórico de acessos** | Nome, ID, aplicativo, data do último acesso e número de conexões, com busca por nome ou ID. |
| 📋 **Detecta ID copiado** | Se houver um ID na área de transferência, ele é sugerido assim que o app abre. |
| 🔑 **Senha opcional** | Para clientes com acesso não supervisionado. A senha **nunca é gravada**. |
| ⌨️ **Atalhos** | `Enter` conecta no recomendado · `F2` AnyDesk · `F3` RustDesk · `Esc` fecha o aviso. |
| 🔎 **Localiza os apps sozinho** | Encontra o AnyDesk e o RustDesk instalados, abertos ou na pasta Downloads (versão portátil). |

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

**Requisitos:** Windows 10 ou 11 (64 bits) e o AnyDesk e/ou o RustDesk instalados.
O Acesso Remoto não substitui esses aplicativos: ele abre a sessão neles.

## 🛠️ Como funciona por dentro

O app chama os clientes oficiais pela linha de comando:

```text
AnyDesk.exe  <ID> [--with-password]        # senha enviada por stdin
rustdesk.exe --connect <ID> [--password <senha>]
```

Os dados ficam só no computador, em `%APPDATA%\AcessoRemoto\`:

| Arquivo | Conteúdo |
|---|---|
| `historico.json` | Clientes, IDs, aplicativo usado, confirmação e data do último acesso |
| `config.json` | Caminho dos executáveis do AnyDesk e do RustDesk |

## 🧑‍💻 Compilando a partir do código

Pré-requisito: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
# Gera dist\AcessoRemoto.exe (arquivo único, não precisa de .NET instalado)
# e dist\AcessoRemoto-Setup.msi
powershell -ExecutionPolicy Bypass -File build.ps1 -Version 1.0.0
```

```text
├── src/AcessoRemoto/        App WPF (.NET 8)
│   ├── Models/              Histórico e configurações
│   ├── Services/            Abertura do AnyDesk/RustDesk, armazenamento e formatação de ID
│   ├── App.xaml             Tema escuro e estilos
│   └── MainWindow.xaml      Interface principal
├── installer/               Instalador MSI (WiX Toolset 5)
├── docs/                    Logo e capturas de tela
└── build.ps1                Build do executável e do instalador
```

---

<div align="center">
<sub>AnyDesk e RustDesk são marcas de seus respectivos proprietários. Este projeto não tem vínculo com eles.</sub>
</div>
