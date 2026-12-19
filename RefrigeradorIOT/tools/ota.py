# Envio do firmware pela rede: POST multipart em http://<upload_port>/update (curl do Windows).
Import("env")
env.Replace(
    UPLOADCMD='curl --fail --show-error --progress-bar -F "firmware=@$SOURCE" http://$UPLOAD_PORT/update'
)
