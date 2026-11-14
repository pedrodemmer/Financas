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
