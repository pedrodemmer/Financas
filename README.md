# Finanças – Serviço Principal

Backend principal de um site de finanças com integração ao WhatsApp. Este serviço é dono do banco de dados e do frontend, e funciona como **gateway** para os outros microserviços da equipe.

## Arquitetura

O sistema é dividido em 4 microserviços:

| Serviço | Responsável | Acesso pelo gateway |
|---|---|---|
| Autenticação | Wagner | `/gateway/auth/*` |
| IA + WhatsApp | Gabriel Sá | `/gateway/ia-whatsapp/*` |
| Open Finance | João P. C. | `/gateway/open-finance/*` |
| **Serviço principal** (este repositório) | Pedro Demmer | `/api/*` |

```
Frontend (Angular) ──► Serviço principal ──► MySQL
                           │
                           ├──► /gateway/auth/*          ──► Autenticação
                           ├──► /gateway/ia-whatsapp/*   ──► IA + WhatsApp
                           └──► /gateway/open-finance/*  ──► Open Finance
```

Quando um dos outros serviços está fora do ar, a API não quebra: `/api/servicos/status` informa que ele está indisponível, e o gateway responde `502`.

## Tecnologias

- **Backend:** C# / ASP.NET Core Web API (.NET 10)
- **Banco:** MySQL 8.4 com EF Core 9 + Pomelo
- **Gateway:** YARP (Reverse Proxy)
- **Documentação da API:** Swagger
- **Testes:** xUnit + FluentAssertions + Moq
- **Ambiente:** Docker + Docker Compose
- **Frontend:** Angular *(em breve)*

## Estrutura do projeto

```
src/
├── Controllers/       Endpoints da API
├── Contracts/         DTOs de request/response
├── Models/            Entidades e enums
├── Services/          Regras de negócio
├── Repositories/      Interfaces e implementações de acesso a dados
├── Data/              DbContext, configurações do EF e Migrations
├── MicroServices/     Clientes HTTP dos outros microserviços
│   ├── Auth/
│   ├── IaWhatsApp/
│   └── OpenFinance/
├── Common/            Tipos compartilhados
├── DependencyInjection.cs
├── Program.cs
└── Dockerfile
tests/
└── Financas.Tests/    Testes automatizados
docker-compose.yml
.env.example
```

## Como rodar

### Pré-requisitos

- [Docker Desktop](https://www.docker.com/products/docker-desktop/)
- [.NET SDK 10](https://dotnet.microsoft.com/download) (para rodar fora do Docker e rodar os testes)

### Com Docker (recomendado)

```bash
# 1. Crie o arquivo de variáveis de ambiente
cp .env.example .env

# 2. Suba a API e o MySQL
docker compose up --build
```

Acesse o Swagger em **http://localhost:8080/swagger**.

As migrações do banco são aplicadas automaticamente quando a API sobe.

### Fora do Docker (Visual Studio / `dotnet run`)

O `.env` é lido só pelo Docker Compose. Para rodar a API direto na sua máquina, deixe o MySQL rodando no Docker e configure a connection string nos *user-secrets* (uma vez só):

```bash
docker compose up -d mysql

dotnet user-secrets set "ConnectionStrings:Financas" "Server=localhost;Port=3306;Database=financas;User=financas;Password=<MYSQL_PASSWORD do .env>" --project src

dotnet run --project src
```

Acesse o Swagger em **http://localhost:5030/swagger**.

> No Visual Studio, use o perfil de execução **`http`**.

### Parar

```bash
docker compose down        # para os containers
docker compose down -v     # para e APAGA os dados do banco
```

## Variáveis de ambiente

Definidas no arquivo `.env` (copiado de `.env.example`). **Nunca commite o `.env`.**

| Variável | Descrição | Padrão |
|---|---|---|
| `MYSQL_DATABASE` | Nome do banco | `financas` |
| `MYSQL_USER` / `MYSQL_PASSWORD` | Usuário e senha da aplicação | — |
| `MYSQL_ROOT_PASSWORD` | Senha do root do MySQL | — |
| `MYSQL_PORTA` | Porta do MySQL na sua máquina | `3306` |
| `API_PORTA` | Porta da API na sua máquina | `8080` |
| `AUTH_URL` | URL do serviço de Autenticação | `http://host.docker.internal:5001/` |
| `IA_WHATSAPP_URL` | URL do serviço de IA + WhatsApp | `http://host.docker.internal:5002/` |
| `OPEN_FINANCE_URL` | URL do serviço de Open Finance | `http://host.docker.internal:5003/` |

> Mudar a senha no `.env` depois que o banco já foi criado **não** altera a senha no MySQL. Para recriar o banco, use `docker compose down -v`.

### Conectar no MySQL Workbench

| Campo | Valor |
|---|---|
| Host | `127.0.0.1` |
| Porta | `3306` |
| Usuário | `financas` (ou `root`) |
| Senha | `MYSQL_PASSWORD` (ou `MYSQL_ROOT_PASSWORD`) do `.env` |

## Endpoints

### Transações

| Método | Rota | Descrição | Respostas |
|---|---|---|---|
| `GET` | `/api/transacoes` | Lista as transações (mais recentes primeiro) | `200` |
| `GET` | `/api/transacoes/{id}` | Busca uma transação | `200`, `404` |
| `POST` | `/api/transacoes` | Cria uma transação | `201`, `400` |
| `PUT` | `/api/transacoes/{id}` | Atualiza uma transação | `200`, `400`, `404` |
| `DELETE` | `/api/transacoes/{id}` | Remove uma transação | `204`, `404` |

Exemplo de corpo para `POST` / `PUT`:

```json
{
  "descricao": "Salário de novembro",
  "valor": 5000.00,
  "tipo": "Receita",
  "categoria": "Trabalho",
  "data": "2026-11-05T00:00:00"
}
```

- `tipo`: `Receita` ou `Despesa`
- `valor` precisa ser maior que zero
- `descricao` é obrigatória
- `categoria` tem no máximo 100 caracteres

### Serviços externos

| Método | Rota | Descrição |
|---|---|---|
| `GET` | `/api/servicos/status` | Mostra se Autenticação, IA + WhatsApp e Open Finance estão disponíveis |

### Gateway

Tudo que chega em `/gateway/{servico}/...` é repassado ao microserviço correspondente, sem o prefixo. Exemplo: `GET /gateway/auth/login` chega no serviço de autenticação como `GET /login`.

## Testes

```bash
dotnet test
```

Os testes cobrem cenários de **sucesso** e de **falha**: dado inválido, recurso inexistente e serviço externo fora do ar. Eles usam banco em memória, então não precisam do Docker rodando.

## Migrações do banco

```bash
# uma vez, após clonar
dotnet tool restore

# criar uma nova migração
dotnet ef migrations add <NomeDaMigracao> -p src -s src -o Data/Migrations
```

## Padrões da equipe

- Toda funcionalidade nova tem testes de sucesso **e** de falha.
- Rode `dotnet test` antes de abrir um PR.
- A comunicação com os outros microserviços passa só pelas interfaces em `src/MicroServices` (ex.: `IAuthClient`), para poder mockar nos testes.
- Segredos só em variáveis de ambiente / `.env`.
- Commits pequenos, com mensagens em português.
