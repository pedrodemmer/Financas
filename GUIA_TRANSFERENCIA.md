# Restaurar o Finanças em outro computador

1. Instale e inicie o Docker Desktop em modo de contêineres Linux.
2. Extraia o ZIP em uma pasta nova com o 7-Zip ou com o `tar.exe` em uma versão do Windows que leia ZIP AES-256. Use a senha fornecida separadamente.
3. Abra o PowerShell na pasta extraída, onde estão os dois arquivos `docker-compose`. O pacote inclui o `.env` com a configuração do Docker e as chaves da Groq, do Gemini e da ElevenLabs, além do identificador da voz.
4. Execute os comandos abaixo para compilar o aplicativo, iniciar os serviços e preencher a conta de demonstração.

```powershell
docker compose -f docker-compose.yml -f docker-compose.development.yml up -d --build --wait --wait-timeout 120
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\scripts\popular-demo.ps1
```

5. Abra o Finanças em <http://localhost:4200> e entre com o e-mail e a senha do arquivo `demo-credentials.local.json`.

O script cadastra a conta do arquivo em um banco novo. Em instalações que já têm essa conta, ele reutiliza o login e preenche os dados de exemplo faltantes. O banco é criado pelo MySQL no computador de destino. O pacote recria os dados fictícios da demonstração.

Se o Windows bloquear o script por ele ter vindo de um download, revise o arquivo e desbloqueie esse script com `Unblock-File -LiteralPath .\scripts\popular-demo.ps1`. Depois, execute o script novamente.

Se a porta padrão estiver ocupada, ajuste as portas no `.env`. Se mudar a porta do frontend, atualize também `CORS_ORIGIN` e acrescente `-BaseUrl http://localhost:4201` ao comando do PowerShell, substituindo `4201` pela porta escolhida.

Para desenvolvimento fora do Docker, consulte [README_VERSAO_ATUAL.md](README_VERSAO_ATUAL.md).
