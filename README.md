# 📸 MediaOrganizer

Organize suas fotos e vídeos enviados pelo navegador em pastas **ANO/MM** (ex.: `2025/01/`).  
A data é identificada via **EXIF/QuickTime** quando disponível; caso contrário, usa-se a **data do arquivo**.  
A interface exibe **progresso em tempo real (SSE)** com etapas, porcentagens, contagem por extensão e estimativas.

---

## ✨ Destaques

- **Upload flexível**: arquivos individuais e/ou pasta inteira (directory upload).
- **Organização automática**: `wwwroot/organized/<nome>/ANO/MM/`.
- **Detecção de data inteligente**: EXIF/QuickTime → fallback para data do arquivo.
- **Acompanhamento ao vivo (SSE)**:
  - Etapas: *listando → categorizando → copiando → finalizando*.
  - Duas barras de progresso (total e da etapa).
  - Métricas por extensão (contagem e tamanho).
  - Tempo decorrido e estimativa de conclusão.
- **Conflito de nomes resolvido**: adiciona sufixo com `yyyyMMdd_HHmmss` + GUID.

---

## 🔌 Endpoints

### `POST /organize?jobId={id}`
- **Corpo (multipart/form-data)**:
- `files` (múltiplos) — arquivos enviados pela UI (inclui os de *directory upload*).
- `destFolderName` (string) — nome da subpasta final dentro de `organized/`.
- **Respostas SSE relacionadas** (ver abaixo).

### `GET /progress/{jobId}` — *Server-Sent Events*
Mensagens enviadas durante o processamento:
- `step`: etapa atual + mensagem.
- `metrics`: total de arquivos/bytes e resumo por extensão.
- `progress`: andamento parcial e total.
- `done`: finalização com contagem de movidos/ignorados e caminho de destino.
- `error`: mensagem de erro.

> Use o **mesmo `jobId`** no `GET` (SSE) e no `POST` (organização) para vincular o progresso ao seu processamento.

---

## ⚙️ Comportamento de organização

- **Detecção de data**: tenta EXIF/QuickTime (ex.: `DateTimeOriginal`, `QuickTimeMovieHeader.Created`).  
  Fallback: `FileInfo.CreationTime`.
- **Destino**: `wwwroot/organized/<destFolderName>/<ANO>/<MM>/`.
- **Arquivos duplicados**: caso o nome exista, gera um novo nome:

- **Extensões suportadas**  
- **Imagens**: `.jpg`, `.jpeg`, `.png`, `.gif`, `.heic`, `.bmp`, `.tiff`, `.tif`, `.webp`  
- **Vídeos**: `.mp4`, `.mov`, `.m4v`, `.avi`, `.mkv`, `.wmv`, `.flv`, `.3gp`

---

## 🛡️ Notas e limitações

- **Tamanho de upload**: limites ampliados no backend; se houver proxy (Nginx/IIS), ajuste também no proxy.
- **Conectividade SSE**: proxies e firewalls podem afetar o fluxo de eventos (mantenha a conexão aberta).
- **Ambiente**: o SDK Web já publica `wwwroot` e `appsettings` por padrão; evite duplicar itens no `.csproj`.

---

## 👤 Autor

**Samuel Novy**  
LinkedIn: https://www.linkedin.com/in/samuelnovy/
