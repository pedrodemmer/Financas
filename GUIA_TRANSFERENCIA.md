# Guia para continuar em outro computador

Este repositório contém a versão atual integrada do Finanças. Para configurar e executar o projeto, siga **[README_VERSAO_ATUAL.md](README_VERSAO_ATUAL.md)**; ele descreve a estrutura atual, o `.env`, os comandos do Docker Compose, os endereços, o cadastro e o desenvolvimento do Angular.

## Requisitos

- Docker Desktop com containers Linux.
- .NET SDK 10 para compilar e executar os testes.
- Node.js 22 ou superior apenas para desenvolver o Angular fora do Docker.

Não copie arquivos `.env`, senhas ou `demo-credentials.local.json` entre computadores. Crie um `.env` local a partir de `.env.example` e gere segredos próprios para o ambiente.
