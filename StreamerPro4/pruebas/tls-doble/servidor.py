"""Servidor TLS de prueba: junta las conexiones de dos en dos (hasta 250 ms) y las contesta a la vez."""
import socket,ssl,threading,sys
c=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER); c.load_cert_chain('c.pem','k.pem')
port=int(sys.argv[1]); N=int(sys.argv[2])
s=socket.create_server(('127.0.0.1',port),backlog=64); bar=threading.Barrier(N)
ok=0; L=threading.Lock()
def h(k):
    global ok
    try: bar.wait(0.25)
    except threading.BrokenBarrierError:
        try: bar.reset()
        except Exception: pass
    try:
        k.settimeout(5); t=c.wrap_socket(k,server_side=True); t.recv(1)
        with L:
            ok+=1; open('saludos.txt','w').write(str(ok))
    except Exception: pass
    finally:
        try: k.close()
        except Exception: pass
while True:
    k,_=s.accept(); k.setsockopt(socket.IPPROTO_TCP,socket.TCP_NODELAY,1); threading.Thread(target=h,args=(k,),daemon=True).start()
