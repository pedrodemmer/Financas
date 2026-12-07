# Finanças com Chie

O Finanças é uma aplicação de gestão financeira pessoal. Você pode acompanhar receitas e despesas, planejar o orçamento mensal e consultar relatórios. A Chie usa os dados da sua conta para responder perguntas sobre saldo, gastos, orçamentos e metas.

## Funcionalidades

- Cadastro, login e perfil com autenticação JWT.
- Registro e edição de transações, orçamentos por categoria, despesas recorrentes e metas de economia.
- Visão geral e relatórios de lançamentos.
- Conversa com a Chie por texto ou áudio no navegador, com leitura das respostas quando a síntese de voz está configurada.
- Integração opcional com WhatsApp para números vinculados a uma conta.

## Arquitetura

O Nginx serve o frontend Angular e encaminha as chamadas de API ao gateway YARP. O gateway valida o JWT nas rotas protegidas e encaminha as requisições aos serviços. A API financeira usa o identificador do usuário para consultar os registros da conta no MySQL.

| Diretório | Componente |
| --- | --- |
| `frontend/` | Interface Angular, proxy de desenvolvimento e configuração do Nginx |
| `services/gateway/` | Gateway YARP para a API financeira, Auth, IA + WhatsApp e Open Finance |
| `services/finance-api/` | API ASP.NET Core em .NET 10, regras de negócio, Chie e acesso ao MySQL via EF Core |
| `services/auth/` | Serviço de cadastro, login, perfil e emissão de tokens |
| `tests/Financas.Tests/` | Testes xUnit de domínio, API e infraestrutura |
| `scripts/` | Script PowerShell para popular uma conta de demonstração |

## Executar localmente

Instale e inicie o Docker Desktop em modo de contêineres Linux. Na raiz do repositório, crie o arquivo de configuração local pelo PowerShell.

```powershell
if (-not (Test-Path -LiteralPath .env)) {
    Copy-Item -LiteralPath .env.example -Destination .env
}
```

No `.env`, substitua `MYSQL_PASSWORD` e `MYSQL_ROOT_PASSWORD` por senhas fortes e preencha `JWT_SECRET` com uma chave aleatória de pelo menos 32 bytes. Você pode gerar a chave no PowerShell 7 com o comando abaixo. Mantenha o `.env` fora do Git.

```powershell
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
```

Inicie o frontend, o gateway, a API financeira, o Auth local e o MySQL.

```powershell
docker compose -f docker-compose.yml -f docker-compose.development.yml up --build -d
```

- [Aplicação](http://localhost:4200)
- [Swagger da API financeira](http://localhost:4200/swagger/index.html)
- [Status dos serviços](http://localhost:4200/api/servicos/status)

Crie uma conta na tela de cadastro. Para popular uma conta de demonstração com dados fictícios no Windows, execute o script abaixo e use as credenciais em `demo-credentials.local.json`.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\popular-demo.ps1
```

O comando abaixo para os serviços e preserva o volume do banco de dados.

```powershell
docker compose -f docker-compose.yml -f docker-compose.development.yml down
```

## Chie e integrações opcionais

| Configuração no `.env` | Uso |
| --- | --- |
| `GROQ_API_KEY` | Chat da Chie e transcrição de áudio em português |
| `GEMINI_API_KEY` | Modelo alternativo em caso de limite de requisições ou erro de servidor da Groq |
| `ELEVENLABS_API_KEY` e `ELEVENLABS_VOICE_ID` | Síntese em áudio das respostas da Chie |
| `WHATSAPP_FINANCIAL_DATA_API_KEY`, `WHATSAPP_FINANCIAL_DATA_PHONE` e `WHATSAPP_FINANCIAL_DATA_USER_ID` | Autenticação do conector Baileys e vínculo entre telefone e conta |
| `IA_WHATSAPP_URL` e `OPEN_FINANCE_URL` | Endereços dos serviços externos acessados pelo gateway |

No aplicativo, abra **Chie** após entrar na conta. Para gravar pelo navegador, permita o uso do microfone em `localhost` ou HTTPS. O aplicativo e o WhatsApp vinculado compartilham o histórico de conversa. [Guia de configuração da Chie e do WhatsApp](README_VERSAO_ATUAL.md#chie-no-aplicativo)

## Rotas principais

| Rota | Uso |
| --- | --- |
| `/api/transacoes` | Consultar e gerenciar receitas e despesas |
| `/api/orcamentos`, `/api/recorrencias`, `/api/metas` e `/api/relatorios` | Planejamento e relatórios financeiros |
| `/api/chie/conversa` e `/api/chie/mensagens` | Histórico e mensagens da Chie no aplicativo |
| `/api/agent/chat` e `/api/agent/chat/audio` | Integração da Chie com WhatsApp |
| `/gateway/auth/` | Cadastro, login, perfil e tokens |
| `/gateway/ia-whatsapp/` e `/gateway/open-finance/` | Acesso aos serviços externos |

## Desenvolvimento

Com o SDK do .NET 10 instalado, compile a solução e rode a suíte de testes na raiz do repositório.

```powershell
dotnet build Financas.slnx
dotnet test Financas.slnx
```

Para desenvolver a interface, use Node.js 24 a partir da versão 24.15. Com o gateway ativo em `localhost:8081` e a porta `4200` livre, inicie o Angular em um terminal separado.

```powershell
Set-Location frontend
npm ci
npm start
```

O servidor de desenvolvimento encaminha `/api` e `/gateway` ao gateway local. Para configurar serviços externos e HTTPS na implantação, consulte as [orientações de produção](README_VERSAO_ATUAL.md#observações-sobre-produção).
