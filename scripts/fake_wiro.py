#!/usr/bin/env python3
"""Plays the part of api.wiro.ai for the tests of both apps, so that no test ever needs an account or costs anything.

Usage: fake_wiro.py <folder> [port]
  <folder>/transcript.json   what the recognition answers (the format of timed_transcript.json of NVIDIA Nemotron 3.5)
  <folder>/writing.txt       what the language model answers
  <folder>/requests.txt      written here: one line of JSON for every request; keys appear only as their first letters
  <folder>/address.txt       written once the server listens: http://127.0.0.1:<port>/v1/
  <folder>/received.m4a      the sound of the last run

The key decides what happens:
  good-…       everything works, all rights
  run-…        a key with Run Access: may not delete files
  read-…       a key with Read Access: may not run anything
  signature-…  wants x-nonce and x-signature made with the secret "right-secret"
  poor-…       not enough balance (code 97)
  limit-…      the spend limit is reached (code 93)
  busy-…       too many tasks at once: refuses two runs, then works (code 96)
  fail-…       the run ends with an error
  slow-…       the task stays in the queue until it is cancelled
  stuck-…      the task runs until it is killed
  broken-…     the first questions about a task get no sensible answer, then it works
  silent-…     the answer to a run never comes
  drop-…       a run arrives, then the connection breaks: nobody can know whether it has begun
  empty-…      there is nothing to hear in the sound
  late-…       a run is answered only after a while
  offline-…    the first thirty questions about tasks are lost, then the network is there again
  hiccup-…     one question about a task is refused because of an error of Wiro's own (code 0)
  nofile-…     the run works, but its files cannot be fetched
  ending-…     the task is just ending: it can be neither cancelled nor killed any more, and a moment later it is over
  deaf-…       the task runs until it is killed, but the first eight requests to stop it are lost, and then four to delete its
               files
  halt-…       the first task works, all others stay in the queue until they are cancelled
  keeps-…      deleting does not work because of an error of Wiro's own
  riddle-…     the recognition answers in a form that nobody knows
  cheap-…      less is charged than the price
  single-…     one task at a time, or code 96
  second-…     every second run is refused: not enough balance (code 97)
  moved-…      every answer sends the caller to another address, where the key must not go
Anything else is an unknown key. Answers are shaped like those described in github.com/wiroai/Wiro-Docs.
"""
import hashlib
import hmac
import json
import os
import socket
import socketserver
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

SECRET = "right-secret"
RECOGNITION = "nvidia/nemotron-3-5-transcribe-30b-a4b"
WRITING = "openai/gpt-6-luna"
KINDS = ("good", "run", "read", "signature", "poor", "limit", "busy", "fail", "slow", "stuck", "broken", "silent", "drop",
         "empty", "late", "offline", "hiccup", "nofile", "ending", "deaf", "halt", "keeps", "riddle", "cheap", "single", "second",
         "moved")
NOTHING_HEARD = {"version": 1, "media": {"from": "input", "param": "inputAudio", "index": 0}, "timing": "word", "speakers": {}, "segments": []}

folder = sys.argv[1]
lock = threading.Lock()
tasks = {}
refusals = {}


def log(entry):
    with lock, open(os.path.join(folder, "requests.txt"), "a", encoding="utf-8") as f:
        f.write(json.dumps(entry, ensure_ascii=False, sort_keys=True) + "\n")


def parts_of(body, content_type):
    """The fields of a multipart body: name -> (file name, type, bytes). Strict, as the real server may be."""
    marker = content_type.split("boundary=", 1)[1].strip().strip('"').encode()
    pieces = body.split(b"--" + marker)
    if pieces[0].strip() or not pieces[-1].startswith(b"--"):
        raise ValueError("the body does not begin and end with the boundary")
    fields = {}
    for piece in pieces[1:-1]:
        if not piece.startswith(b"\r\n") or not piece.endswith(b"\r\n"):
            raise ValueError("a part is not framed by line breaks")
        head, data = piece[2:-2].split(b"\r\n\r\n", 1)
        name = file_name = kind = None
        for line in head.decode("utf-8").split("\r\n"):
            key, value = line.split(":", 1)
            if key.lower() == "content-type":
                kind = value.strip()
            if key.lower() == "content-disposition":
                for item in value.split(";")[1:]:
                    k, v = item.strip().split("=", 1)
                    if k == "name":
                        name = v.strip('"')
                    if k == "filename":
                        file_name = v.strip('"')
        fields[name] = (file_name, kind, data)
    return fields


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def answer(self, value, status=200, kind="application/json"):
        data = value if isinstance(value, bytes) else json.dumps(value, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def hang_up(self):
        self.close_connection = True
        self.connection.shutdown(socket.SHUT_RDWR)

    def send_away(self, status):
        self.send_response(status)
        self.send_header("Location", "http://127.0.0.1:%d/v1/Elsewhere" % self.server.server_port)
        self.send_header("Content-Length", "0")
        self.end_headers()

    def refuse(self, code, message, status=200):
        self.answer({"result": False, "errors": [{"time": int(time.time()), "code": code, "message": message}]}, status)

    def do_GET(self):
        name = self.path.rsplit("/", 1)[-1]
        token = self.path.split("/")[2] if self.path.count("/") >= 3 else ""
        task = tasks.get(token)
        # Files are public: whoever asks for one must not send the key along.
        log({"get": name, "hasKey": "x-api-key" in self.headers, "agent": self.headers.get("User-Agent", "")})
        if task is None or task["deleted"] or name not in task["files"]:
            return self.answer(b"not found", 404, "text/plain")
        if task["kind"] == "nofile":
            return self.answer(b"<html>503 Service Unavailable</html>", 503, "text/html")
        self.answer(task["files"][name], 200, "application/json" if name.endswith(".json") else "text/plain; charset=utf-8")

    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", "0")))
        path = self.path[len("/v1/"):] if self.path.startswith("/v1/") else ""
        key = self.headers.get("x-api-key", "")
        kind = key.split("-", 1)[0]
        entry = {"post": path, "key": kind, "agent": self.headers.get("User-Agent", "")}
        if not key:
            log(entry)
            return self.refuse(99, "Authorization bearer token is not founded in headers.", 401)
        if kind not in KINDS:
            log(entry)
            return self.refuse(0, "Project authorization is not founded.", 401)
        if kind == "signature":
            nonce, signature = self.headers.get("x-nonce", ""), self.headers.get("x-signature", "")
            entry["signed"] = bool(signature)
            if not signature or not nonce:
                log(entry)
                return self.refuse(0, "Project requires signature authentication. x-signature and x-nonce headers are required.", 401)
            if not hmac.compare_digest(signature, hmac.new(key.encode(), (SECRET + nonce).encode(), hashlib.sha256).hexdigest()):
                log(entry)
                return self.refuse(0, "Project authorization is not valid.", 401)
        if kind == "moved":
            log(entry)
            refusals["moved"] = refusals.get("moved", 0) + 1
            return self.send_away(302 if refusals["moved"] % 2 else 307)
        if kind == "offline" and path.startswith("Task/"):
            refusals["offline"] = refusals.get("offline", 0) + 1
            if refusals["offline"] <= 30:
                return self.hang_up()
        if kind == "deaf" and path in ("Task/Cancel", "Task/Kill", "Task/InputOutputDelete"):
            what, most = ("deaf-delete", 4) if path == "Task/InputOutputDelete" else ("deaf-stop", 8)
            refusals[what] = refusals.get(what, 0) + 1
            if refusals[what] <= most:
                return self.hang_up()
        try:
            if path.startswith("Run/"):
                return self.run(path[4:], kind, key, body, entry)
            fields = json.loads(body or b"{}")
            entry["fields"] = {k: v for k, v in fields.items() if k not in ("tasktoken", "socketaccesstoken")}
            log(entry)
        except OSError:         # whoever has asked is not there any more
            self.close_connection = True
            return
        except Exception as e:  # noqa: BLE001 - the test shall see what was wrong with the request
            entry["wrong"] = str(e)
            log(entry)
            return self.refuse(0, "Request could not be read: " + str(e), 400)
        if path == "Wallet/List":
            return self.answer({"result": True, "errors": [], "wallet": [
                {"symbol": "USD", "uuid": "user-uuid-1", "amount": "0.3" if kind == "poor" else "12.5", "giftedamount": "0", "storeamount": "0"}]})
        if path == "SpendLimit/List":
            if kind == "read":
                return self.refuse(0, "This project's API key has Read access: it can't call /SpendLimit/List.", 403)
            return self.answer({"result": True, "errors": [], "list": [], "total": 0,
                                "caller": {"surface": "api", "projectid": "48211", "keyaccess": "run" if kind == "run" else "full"}})
        if not path.startswith("Task/"):
            return self.refuse(0, "Parsing url error.", 404)
        token = fields.get("tasktoken") or fields.get("socketaccesstoken") or fields.get("taskid")
        task = next((t for t in tasks.values() if token in (t["token"], t["id"])), None)
        if task is None:
            return self.refuse(0, "There is no task yet.")
        getattr(self, path[5:].lower(), lambda t, k: self.refuse(0, "Parsing url error.", 404))(task, kind)

    # ------------------------------------------------------------------ Run

    def run(self, model, kind, key, body, entry):
        content_type = self.headers.get("Content-Type", "")
        if content_type.startswith("multipart/form-data"):
            parts = parts_of(body, content_type)
            entry["fields"] = {k: v[2].decode("utf-8") for k, v in parts.items() if v[0] is None}
            entry["files"] = {k: {"name": v[0], "type": v[1], "size": len(v[2])} for k, v in parts.items() if v[0] is not None}
            sound = parts.get("inputAudio")
            if sound is not None:
                with open(os.path.join(folder, "received.m4a"), "wb") as f:
                    f.write(sound[2])
        else:
            entry["fields"] = json.loads(body or b"{}")
        log(entry)
        if kind == "read":
            return self.refuse(0, "This project's API key has Read access: it can find models, read prices and read its own tasks and balance, "
                                  "but it can't call /Run/{owner}/{model}. A signed-in owner or admin can change the project's Key Access.", 403)
        if kind == "poor":
            return self.refuse(97, "Insufficient balance")
        if kind == "limit":
            return self.refuse(93, "Project spend limit reached. It resets on 2027-01-01 00:00 UTC.")
        if kind == "busy":
            refusals["busy"] = refusals.get("busy", 0) + 1
            if refusals["busy"] % 3:
                return self.refuse(96, "Too many concurrent tasks.")
        if kind == "single" and any(t["kind"] == kind and t["status"] not in ("task_postprocess_end", "task_cancel") for t in list(tasks.values())):
            return self.refuse(96, "Too many concurrent tasks.")
        if kind == "second":
            refusals["second"] = refusals.get("second", 0) + 1
            if refusals["second"] % 2 == 0:
                return self.refuse(97, "Insufficient balance")
        if kind == "silent":
            time.sleep(600)
            return
        if kind == "drop":
            return self.hang_up()
        written = ""
        if model == RECOGNITION:
            if "inputAudio" not in entry.get("files", {}):
                return self.refuse(120, "Request files [inputAudio] required")
            with open(os.path.join(folder, "transcript.json"), encoding="utf-8") as f:
                heard = NOTHING_HEARD if kind == "empty" else json.load(f)
            files = {"transcript.txt": "\n".join(s["text"] for s in heard["segments"]).encode("utf-8"),
                     "timed_transcript.json": json.dumps({"version": 9, "lines": []} if kind == "riddle" else heard, ensure_ascii=False).encode("utf-8")}
        elif model == WRITING:
            if not entry["fields"].get("prompt"):
                return self.refuse(120, "Request parameter [prompt] required")
            files = {}
            with open(os.path.join(folder, "writing.txt"), encoding="utf-8") as f:
                written = f.read()
        else:
            return self.refuse(1, "slug-owner-project-not-exist")
        with lock:
            number = str(2221 + len(tasks))
            token = hashlib.sha256((number + "token").encode()).hexdigest()[:30]
            is_first = all(t["key"] != key for t in tasks.values())
            tasks[token] = {"id": number, "token": token, "key": key, "kind": kind, "asked": 0, "status": "task_queue", "files": files, "written": written, "deleted": False, "model": model,
                            "isFirst": is_first, "killed": 0}
        if kind == "late":
            time.sleep(0.8)
        self.answer({"result": True, "errors": [], "taskid": number, "socketaccesstoken": token})

    # ------------------------------------------------------------------ Task

    def row(self, task):
        is_over = task["status"] in ("task_postprocess_end", "task_cancel")
        failed = task["kind"] == "fail"
        outputs = []
        if task["status"] == "task_postprocess_end" and not failed and not task["deleted"]:
            for name, data in task["files"].items():
                outputs.append({"id": hashlib.md5(name.encode()).hexdigest(), "name": name, "size": str(len(data)),
                                "contenttype": "application/json" if name.endswith(".json") else "text/plain",
                                "url": "http://%s/files/%s/%s" % (self.headers["Host"], task["token"], name)})
            if task["written"]:
                outputs.append({"contenttype": "raw", "content": {
                    "prompt": "", "raw": task["written"], "thinking": [], "answer": [task["written"]],
                    "segments": [{"type": "answer", "text": task["written"]}]}})
        return {"id": task["id"], "socketaccesstoken": task["token"], "parameters": {}, "status": task["status"],
                "pexit": ("1" if failed else "0") if is_over else "", "debugoutput": task["written"] if is_over and not failed else "",
                "debugerror": "The input audio could not be read." if failed and is_over else "",
                "elapsedseconds": "6.0000" if is_over else "0", "totalcost": "0" if failed or not is_over else "0.002400000000",
                "chargedcost": "0" if task["status"] == "task_cancel" else "0.001800000000" if task["kind"] == "cheap" and is_over else None,
                "outputs": outputs}

    def detail(self, task, kind):
        task["asked"] += 1
        if kind == "broken" and task["asked"] <= 3:
            return self.answer(b"<html>502 Bad Gateway</html>", 502, "text/html")
        if kind == "hiccup" and task["asked"] == 2:
            return self.refuse(0, "Internal error, please try again later.")
        if task["status"] not in ("task_postprocess_end", "task_cancel"):
            steps = ["task_queue", "task_start", "task_end", "task_postprocess_end"]
            step = min(task["asked"] - 1, len(steps) - 1)
            task["status"] = {"slow": "task_queue", "stuck": "task_start", "deaf": "task_start", "ending": "task_end"}.get(kind, steps[step])
            if kind == "halt" and not task["isFirst"]:
                task["status"] = "task_queue"
        self.answer({"total": "1", "errors": [], "tasklist": [self.row(task)], "result": True})

    def cancel(self, task, kind):
        if task["status"] != "task_queue":
            return self.refuse(1, "Task is not in a cancellable state.")
        task["status"] = "task_cancel"
        self.answer({"errors": [], "tasklist": [self.row(task)], "result": True})

    def kill(self, task, kind):
        if kind == "ending":
            task["killed"] += 1
            if task["killed"] == 3:
                task["status"] = "task_postprocess_end"
            return self.refuse(1, "Task could not be killed: Process ended")
        task["status"] = "task_cancel"
        self.answer({"errors": [], "tasklist": [self.row(task)], "result": True})

    def inputoutputdelete(self, task, kind):
        if kind == "run":
            return self.refuse(0, "This project's API key has Run access: it can't call /Task/InputOutputDelete.", 403)
        if kind == "keeps":
            return self.answer(b"<html>503 Service Unavailable</html>", 503, "text/html")
        if task["status"] not in ("task_postprocess_end", "task_cancel"):
            return self.refuse(0, "Task must be completed or cancelled before deleting files")
        task["deleted"] = True
        self.answer({"result": True, "errors": []})


class Server(ThreadingHTTPServer):
    daemon_threads = True

    def server_bind(self):
        # Python would ask the network for the name of this address, and macOS its user whether it may.
        socketserver.TCPServer.server_bind(self)
        self.server_name, self.server_port = self.server_address[:2]


server = Server(("127.0.0.1", int(sys.argv[2]) if len(sys.argv) > 2 else 0), Handler)
address = "http://127.0.0.1:%d/v1/" % server.server_address[1]
with open(os.path.join(folder, "address.txt"), "w", encoding="utf-8") as f:
    f.write(address)
print(address, flush=True)
server.serve_forever()
