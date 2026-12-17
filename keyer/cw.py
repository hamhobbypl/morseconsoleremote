alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.,?/=+-@"
codes = dict(zip(alphabet, (".- -... -.-. -.. . ..-. --. .... .. .--- -.- .-.. -- -. --- .--. --.- .-. ... - ..- ...- .-- -..- -.-- --.. "
                            "----- .---- ..--- ...-- ....- ..... -.... --... ---.. ----. .-.-.- --..-- ..--.. -..-. -...- .-.-. -....- .--.-.").split()))

prosigns = {
    "<AR>": ".-.-.", "<AS>": ".-...", "<BT>": "-...-", "<KN>": "-.--.",
    "<SK>": "...-.-", "<KA>": "-.-.-", "<SN>": "...-.", "<HH>": "........",
    "<SOS>": "...---...", "<BK>": "-...-.-", "<CL>": "-.-..-..",
}
codes.update(prosigns)

def pulses(ch, speed):
    unit = (384000 + speed//2)//speed
    times, levels = [], []
    def add(level, count):
        n = count * unit
        while n:
            parts = (n + 31999)//32000
            part = n//parts
            times.append(part)
            levels.append(level)
            n -= part
    if ch == '_':
        add(0, 4)
    else:
        pattern = ch[1:] if ch[0] in "!~" else codes[ch]
        for i, element in enumerate(pattern):
            add(1, 1 if element == '.' else 3)
            add(0, 3 if i == len(pattern)-1 and ch[0] != "~" else 1)
    if len(times) % 2:
        times[-1] -= 1
        times.append(1)
        levels.append(0)
    return times, levels

class Receiver:
    def __init__(self, token):
        self.token = token.encode()
        self.queue = []
        self.recent = []
        self.rx = self.errors = 0
        self.last = '-'

    def handle(self, data, busy):
        fields = data.split()
        if not fields or fields[0] != self.token:
            return None
        if fields[1:] == [b'PING']:
            return 'PONG %d %d %d' % (len(self.queue),busy,self.rx)
        try:
            _, ident, speed, ch = fields
            if len(ident)!=8 or any(x not in b'0123456789abcdef' for x in ident):
                raise ValueError
            if len(speed)>2 or any(x<48 or x>57 for x in speed):
                raise ValueError
            speed = int(speed)
            if not 5 <= speed <= 60 or not 1 <= len(ch) <= 9 or any(x > 127 for x in ch):
                raise ValueError
            ch = ch.decode().upper()
            if ch[0] in "!~":
                if len(ch) < 2 or any(mark not in ".-" for mark in ch[1:]):
                    raise ValueError
            elif ch not in codes and ch != '_':
                raise ValueError
        except ValueError:
            self.errors += 1
            return 'ERR FORMAT'
        label = ident.decode()
        if ident in self.recent:
            return 'ACK '+label
        if len(self.queue)>=128:
            self.errors += 1
            return 'FULL '+label
        self.queue.append((ch,speed))
        self.rx += 1
        self.last = '%s %d' % (ch,speed)
        self.recent.append(ident)
        if len(self.recent)>256:
            self.recent.pop(0)
        return 'ACK '+label

