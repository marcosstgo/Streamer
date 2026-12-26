import base64,json,os,subprocess,sys,urllib.request
sys.argv=[sys.argv[0]]
L=open("voz.py").read(); ns={}
exec(L[L.index("LINEAS = ["):L.index("var = sys.argv")],ns)
k=os.environ["GEMINI_API_KEY"]
for i,t in enumerate(ns["LINEAS"],1):
    w=f"voz/calmado/{i:02d}.wav"
    d=float(subprocess.run(["ffprobe","-v","error","-show_entries","format=duration","-of","csv=p=0",w],capture_output=True,text=True).stdout)
    body={"contents":[{"parts":[{"inlineData":{"mimeType":"audio/wav","data":base64.b64encode(open(w,"rb").read()).decode()}},{"text":"Transcribe exactamente lo que se dice. Solo el texto."}]}]}
    r=json.load(urllib.request.urlopen(urllib.request.Request("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash:generateContent",data=json.dumps(body).encode(),headers={"x-goog-api-key":k,"Content-Type":"application/json"}),timeout=90))
    print(i,f"{d:.2f}s |",r["candidates"][0]["content"]["parts"][0]["text"].strip())
