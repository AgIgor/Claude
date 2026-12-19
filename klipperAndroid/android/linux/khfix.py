# Carregado em todo Python dos venvs (via kh.pth).
# O SELinux do Android só deixa os apps usarem alguns ioctl/flock na porta
# virtual (/dev/pts). O pyserial do Klipper pede três coisas que ele nega:
#   - flock exclusivo (exclusive=True)      -> "Could not exclusively lock port"
#   - TCGETS2/TCSETS2 para baud fora do padrão (250000) -> "Failed to set custom baud rate"
#   - TIOCM* para DTR/RTS
# Numa porta virtual nada disso tem efeito: o baud real é o que o app usa no USB.
# Então, quando o Android nega, finge que deu certo. Outros erros passam normalmente.
import errno
import fcntl

_NEGADO = (errno.EACCES, errno.EPERM)

# Mesmos números em arm64 e armv7 (ioctl genérico do Linux).
_IOCTL_SERIAL = {
    0x802C542A,  # TCGETS2
    0x402C542B,  # TCSETS2
    0x402C542C,  # TCSETSW2
    0x402C542D,  # TCSETSF2
    0x5415,      # TIOCMGET
    0x5416,      # TIOCMBIS
    0x5417,      # TIOCMBIC
    0x5418,      # TIOCMSET
}

_flock = fcntl.flock
_ioctl = fcntl.ioctl


def flock(fd, op):
    try:
        return _flock(fd, op)
    except OSError as e:
        if e.errno in _NEGADO + (errno.EINVAL, errno.ENOTSUP):
            return None
        raise


def ioctl(fd, req, arg=0, mutate_flag=True):
    try:
        return _ioctl(fd, req, arg, mutate_flag)
    except OSError as e:
        if (req & 0xFFFFFFFF) in _IOCTL_SERIAL and e.errno in _NEGADO + (errno.ENOTTY, errno.EINVAL):
            # mesmo retorno que o ioctl daria: bytes ecoam, buffer mutável devolve 0
            return arg if isinstance(arg, (bytes, str)) else 0
        raise


fcntl.flock = flock
fcntl.ioctl = ioctl
