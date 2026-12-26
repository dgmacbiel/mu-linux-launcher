# Mu Linux Launcher

Launcher oficial multiplataforma (Windows e Linux) para o servidor **Mu Linux** (Season 6 / OpenMU), desenvolvido em .NET 8 e Avalonia UI.

Na primeira execução, o próprio launcher baixa, extrai e configura automaticamente o cliente completo do jogo (**MuMain v1.51.0** + dados oficiais + músicas e sons Season 6).

---

## Download

Baixe a versão mais recente na página de **[Releases](https://github.com/dgmacbiel/mu-linux-launcher/releases/latest)**:

| Sistema | Arquivo | Uso recomendado |
|---|---|---|
| **Windows (64-bit)** | [`MuLinux-win-x64.exe`](https://github.com/dgmacbiel/mu-linux-launcher/releases/latest/download/MuLinux-win-x64.exe) | Executável único, basta abrir |
| **Linux (AppImage)** | [`MuLinux-x86_64.AppImage`](https://github.com/dgmacbiel/mu-linux-launcher/releases/latest/download/MuLinux-x86_64.AppImage) | Portátil para a maioria das distros |
| **Linux (Binário)** | [`MuLinux-linux-x64`](https://github.com/dgmacbiel/mu-linux-launcher/releases/latest/download/MuLinux-linux-x64) | Binário nativo standalone |

---

## Como usar

### Windows
1. Baixe `MuLinux-win-x64.exe` e dê duplo clique para abrir.
2. **Aviso do Windows SmartScreen:** por ser um executável sem certificado pago, o Windows pode exibir *"O Windows protegeu o computador"*. Clique em **Mais informações** e depois em **Executar assim mesmo**.
3. Aguarde a instalação automática do cliente concluir e clique em **JOGAR**.

### Linux
1. Baixe o AppImage (ou o binário nativo) e conceda permissão de execução:
   ```bash
   chmod +x MuLinux-x86_64.AppImage
   ./MuLinux-x86_64.AppImage
   ```
2. Aguarde a instalação automática do cliente concluir e clique em **JOGAR**.

---

## Instalação automática do cliente

Se nenhum cliente for encontrado na pasta do launcher ou no diretório padrão, a instalação inicia automaticamente em 3 etapas (~770 MB de download / ~1,2 GB em disco):

1. **Cliente MuMain v1.51.0** (binários nativos para Windows ou Linux).
2. **Arquivos base do jogo** (`Data/` e `fonts/` oficiais do MuMain).
3. **Pacote de áudio Season 6** (músicas e efeitos sonoros).

> **Retomada automática:** se a internet cair ou você cancelar no meio, cada etapa concluída fica marcada — basta abrir o launcher novamente e clicar em **INSTALAR** para continuar de onde parou.

### Pastas padrão

| Item | Windows | Linux |
|---|---|---|
| **Cliente instalado** | `%LOCALAPPDATA%\MuLinux\Client` | `~/.local/share/MuLinux/Client` |
| **Configurações do launcher** | `%APPDATA%\MuLinuxLauncher` | `~/.config/MuLinuxLauncher` |
| **Perfil do jogo (`config.ini`)** | `%APPDATA%\MuMain\MuLinux` | `~/.local/share/MuMain/MuLinux` |

---

## Recursos

- **Auto-instalador integrado** com barra de progresso e retomada por etapa.
- **Atualização automática** de endereço do servidor e aviso de novas versões do launcher via `manifest.json`.
- **Bridge TCP local** embutida para conectar o cliente ao servidor remoto sem precisar editar arquivos manualmente.
- **Configurações gráficas e de áudio** (resolução, modo janela/tela cheia, volume de música/sons e login salvo) sincronizadas diretamente com o `config.ini` do MuMain.

---

## Compilar a partir do código-fonte

O script `build.sh` gera os três artefatos (`win-x64`, `linux-x64` e `AppImage`) em `dist/` usando Docker (.NET 8 SDK + `appimagetool`):

```bash
./build.sh
```
