# Como usar a versão atual do Finanças

Este guia acompanha a versão atual integrada nesta pasta. O `README.md` foi preservado como a documentação original do repositório; consulte este arquivo para executar a versão com frontend Angular, gateway YARP separado, API financeira e Auth.

## Estrutura atual

- `frontend/`: aplicação Angular servida pelo Nginx.
- `services/gateway/`: gateway YARP separado, valida JWT e encaminha as rotas.
- `services/finance-api/`: API financeira e acesso aos dados.
- `services/auth/`: cadastro, login, perfil e tokens.
- `docker-compose.yml`: ambiente de produção, com Auth e serviços externos configurados por URL.
- `docker-compose.development.yml`: adiciona o Auth local para desenvolvimento.

Fluxo principal: navegador → Nginx → gateway → API financeira ou microserviço correspondente. O MySQL é acessado pela rede privada do Compose.

## Pré-requisitos

- Docker Desktop iniciado, usando containers Linux.
- .NET SDK 10 para compilar e executar testes fora do Docker.
- Node.js 22 ou superior somente se for desenvolver o Angular fora do Docker.

## Preparar e iniciar localmente

Abra o PowerShell na raiz deste repositório (`C:\Users\wagne\source\repos\Financas`). Crie o `.env` somente se ainda não existir:

```powershell
if (-not (Test-Path .env)) { Copy-Item .env.example .env }
```

Edite `.env` e substitua as senhas de exemplo por senhas locais fortes. Configure `JWT_SECRET` com pelo menos 32 bytes; para gerar uma chave no PowerShell:

```powershell
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
```

Use o mesmo `JWT_SECRET`, `JWT_ISSUER` e `JWT_AUDIENCE` no Auth, no gateway e na API financeira. O `.env` contém segredos locais e não deve ser commitado.

Inicie MySQL, Auth, API financeira, gateway e frontend:

```powershell
docker compose -f docker-compose.yml -f docker-compose.development.yml up --build -d
```

Confira os containers e os logs:

```powershell
docker compose -f docker-compose.yml -f docker-compose.development.yml ps
docker compose -f docker-compose.yml -f docker-compose.development.yml logs -f frontend gateway finance-api auth mysql
```

Abra:

- Aplicação Angular: <http://localhost:4200>
- Status mínimo: <http://localhost:4200/api/servicos/status>
- Swagger da API financeira em Development: <http://localhost:4200/swagger>
- Gateway para ferramentas locais: <http://127.0.0.1:8081>

O cadastro está disponível na tela de registro. Não há email ou senha demo embutidos. O script `scripts/popular-demo.ps1` pode criar uma conta e dados fictícios; a senha é gravada em `demo-credentials.local.json`, que é ignorado pelo Git.

## Rotas usadas pelo frontend

- Autenticação: `/gateway/auth/...`
- IA + WhatsApp: `/gateway/ia-whatsapp/...`
- Open Finance: `/gateway/open-finance/...`
- API financeira: `/api/...`

O gateway valida o JWT nas rotas protegidas e a API financeira também valida o token. A API financeira filtra os dados pelo usuário identificado no claim `sub`.

## Chie no aplicativo

Defina `GROQ_API_KEY` e `GEMINI_API_KEY` no `.env`. A API financeira usa o mesmo prompt e as mesmas ferramentas de consulta na web e no WhatsApp.

- A Groq atende primeiro com `openai/gpt-oss-120b` em `https://api.groq.com/openai/v1`. [Modelo da Groq](https://console.groq.com/docs/model/openai/gpt-oss-120b)
- Se a Groq retornar HTTP 429 ou 5xx, o Gemini `gemini-3.8-flash` refaz o turno em `https://generativelanguage.googleapis.com/v1beta/openai/`. [Modelo do Gemini](https://aistudio.google.com/docs/models/gemini-3.8-flash)

Fora do Compose, configure `Groq__ApiKey` e `Gemini__ApiKey` no ambiente da API financeira.

Recompile e inicie a aplicação com o Compose. Depois de entrar, escolha **Chie** no menu. Em um navegador compatível, use o microfone para gravar e pressione o botão de parar para enviar a pergunta. A gravação requer permissão para o microfone em `localhost` ou HTTPS. O botão de envio de arquivos aceita WebM e WAV de até 25 MB.

A API envia a gravação ao Groq para transcrever com `whisper-large-v3-turbo` em português, usando a mesma chave do chat. A Chie processa a transcrição no modo de voz e registra a pergunta transcrita e a resposta no histórico compartilhado. [Transcrição no Groq](https://console.groq.com/docs/speech-to-text)

A Chie consulta lançamentos, orçamentos, despesas recorrentes e metas. Os cálculos usam os dados da conta no Finanças. Os provedores de linguagem recebem as perguntas, os parâmetros das consultas e indicadores como a presença de registros. A API financeira monta os resultados exibidos na conversa. Use **Transações** no aplicativo para registrar, editar ou excluir lançamentos.

Para ouvir as respostas, configure `ELEVENLABS_API_KEY` e `ELEVENLABS_VOICE_ID` no `.env` com uma voz em português do Brasil. Fora do Compose, use `ElevenLabs__ApiKey` e `ElevenLabs__VoiceId`. O aplicativo tenta tocar a resposta após uma pergunta por áudio. Use **Ouvir resposta** para reproduzir quando preferir.

O ElevenLabs recebe o texto da resposta selecionada, que pode incluir os valores consultados, e devolve MP3 usando `eleven_flash_v2_5` e `mp3_44100_128`. A API reaproveita o áudio em memória para a mesma conta, voz e resposta. [API de síntese](https://elevenlabs.io/docs/api-reference/text-to-speech/convert)

O aplicativo e o WhatsApp vinculado compartilham as últimas 30 interações da conta. **Nova conversa** apaga o histórico salvo no Finanças e reinicia o contexto nos dois canais.

## Chie no WhatsApp

O Baileys do projeto WhatsappAgent encaminha mensagens para a Chie na API financeira. O mesmo assistente consulta os dados da conta e retorna a resposta de cada mensagem. [Configuração do Baileys](https://github.com/GabrielSaH/WhatsappAgent/blob/main/Baileys%20API/.env.example)

1. No `.env` do Finanças, configure `WHATSAPP_FINANCIAL_DATA_API_KEY` com uma chave aleatória exclusiva para a integração. Preencha `WHATSAPP_FINANCIAL_DATA_PHONE` com o número do remetente, incluindo o código do país e apenas dígitos. Use o `id` da conta correspondente em `WHATSAPP_FINANCIAL_DATA_USER_ID`. A rota autenticada `GET /gateway/auth/api/v1/users/me` retorna esse identificador. Para a página de status consultar o Baileys, aponte `IA_WHATSAPP_URL` para a URL do conector. No Compose de desenvolvimento com Baileys na máquina local, use `http://host.docker.internal:3000/`.
2. Na raiz do Finanças, aplique a configuração com `docker compose -f docker-compose.yml -f docker-compose.development.yml up -d --build finance-api gateway frontend`.
3. No `.env` da pasta `Baileys API` do WhatsappAgent, ajuste as variáveis abaixo. Se precisar criar o arquivo, use o `.env.example` do Baileys e preencha também o `BOT_API_KEY` dele. Em outra máquina, use a URL HTTPS do Finanças com o caminho `/api/agent`.

   ```dotenv
   AI_API_URL=http://127.0.0.1:8081/api/agent
   AI_API_KEY=<mesma chave de WHATSAPP_FINANCIAL_DATA_API_KEY>
   IGNORE_GROUPS=true
   ```

4. Dentro de `Baileys API`, instale as dependências com `npm install` se for a primeira execução. Inicie o conector nessa pasta com `npm run dev`. Se já houver uma sessão pareada, aponte `AUTH_DIR` para o diretório dela. Para parear, leia o QR do Baileys. Envie **Qual é o meu saldo?** de um número vinculado e abra a Chie no aplicativo para continuar a conversa.

O Baileys chama `POST /api/agent/chat` com o telefone do remetente e o texto da mensagem. A rota exige a chave de integração e retorna somente a resposta da Chie àquela mensagem. Para um número sem vínculo, a resposta orienta o usuário a vincular a própria conta. Para adicionar vínculos, forneça os pares `DadosWhatsApp__Vinculos__1__Telefone` e `DadosWhatsApp__Vinculos__1__UsuarioId` no ambiente da API financeira, incrementando o índice para cada par.

No projeto externo `WhatsappAgent`, falta adaptar o conector para baixar a mídia de voz pelo Baileys e chamar `POST /api/agent/chat/audio` com a mesma chave de integração. Envie `multipart/form-data` com `userId` igual ao telefone do remetente, `messageId` igual ao ID da mensagem quando disponível e `audio` com o arquivo OGG de até 25 MB. A API retorna `reply` com o texto e inclui `audioBase64` quando o ElevenLabs gera o MP3. Decodifique `audioBase64` e envie os bytes com o tipo `audio/mpeg`. Quando o campo estiver ausente, envie `reply` como texto. A reentrega com o mesmo identificador e arquivo reaproveita a resposta salva.

## Parar e preservar o banco

```powershell
docker compose -f docker-compose.yml -f docker-compose.development.yml down
```

Para apagar também o banco local, use `down -v`; isso remove permanentemente o volume `mysql-data`.

## Desenvolvimento fora do Docker

Com gateway e serviços necessários em execução:

```powershell
Set-Location frontend
npm ci
npm start
```

O Angular usa o proxy em `frontend/src/proxy.conf.json`, que aponta `/api` e `/gateway` ao gateway local em `http://localhost:8081`.

## Compilar e testar

Na raiz do repositório:

```powershell
dotnet build Financas.slnx
dotnet test Financas.slnx
```

## Observações sobre produção

O Compose principal inicia frontend, gateway, API financeira e MySQL. O Auth, a IA + WhatsApp e o Open Finance precisam estar disponíveis nas URLs configuradas em `AUTH_URL`, `IA_WHATSAPP_URL` e `OPEN_FINANCE_URL`. Em produção, essas URLs devem usar HTTPS. Este Compose não termina TLS no Nginx; configure TLS no proxy ou load balancer que fica à frente do frontend antes de publicar o sistema na internet.
