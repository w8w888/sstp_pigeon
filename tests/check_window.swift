// Drives the real window against pretend_core.py, without showing it. Built by check.sh.
import AppKit
import WebKit

@main struct Check {
    static var bad = 0
    @MainActor static func main() async {
        let here = URL(fileURLWithPath: CommandLine.arguments[1]), pictures = CommandLine.arguments[2]
        NSApplication.shared.setActivationPolicy(.prohibited)
        let c = Controller(folder: here.appendingPathComponent("src"), coreFile: here.appendingPathComponent("tests/pretend_core.py"))
        signal(SIGPIPE, SIG_IGN)
        c.makeMenus(); c.makeWindow(); c.startCore(); c.load()

        func js(_ s: String) async -> Any? {
            do { return try await c.web.callAsyncJavaScript(s, arguments: [:], in: nil, contentWorld: .page) }
            catch { print("  script error: \(error)"); return nil }
        }
        func until(_ name: String, _ test: String) async {
            for _ in 0..<100 {
                if await js("return !!(\(test))") as? Bool == true { print("ok    " + name); return }
                try? await Task.sleep(nanoseconds: 60_000_000)
            }
            bad += 1; print("FAIL  " + name)
        }
        func picture(_ name: String, dark: Bool = false) async {
            c.window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            try? await Task.sleep(nanoseconds: 300_000_000)
            guard let i = try? await c.web.takeSnapshot(configuration: nil), let t = i.tiffRepresentation,
                  let p = NSBitmapImageRep(data: t)?.representation(using: .png, properties: [:]) else { return print("no picture") }
            try? p.write(to: URL(fileURLWithPath: pictures + "/" + name + ".png"))
        }
        let type = "const set=(e,v)=>{e.value=v;e.dispatchEvent(new Event('input'))};"

        await until("connects by itself", "document.getElementById('state').textContent==='Connected'")
        await until("four messages shown", "document.querySelectorAll('.msg').length===4")
        await until("people count", "document.getElementById('why').textContent.startsWith('88')")
        await until("vote count", "document.getElementById('list').textContent.includes('Vote 3')")
        await until("message text can't become page content", "!document.querySelector('#list img, #list .say b') && document.getElementById('list').textContent.includes('<img src=x')")
        await until("mention is flagged", "document.querySelectorAll('.msg.watch').length===1")
        await until("read-only channel isn't offered", "[...document.querySelectorAll('#to option')].every(o=>o.value!=='更新情報') && document.querySelectorAll('#to option').length===2")
        await until("Send is off with nothing written", "document.getElementById('send').disabled")
        await picture("1-start")
        _ = await js(type + "set(document.querySelector('.row textarea'),'こんばんは。100%元気？'); document.getElementById('add').click(); set(document.querySelectorAll('.row textarea')[1],'おう。'); set(document.getElementById('ghost'),'なる')")
        await until("Send turns on", "!document.getElementById('send').disabled")
        _ = await js("document.getElementById('try').click(); document.getElementById('send').click()")
        await until("asks before sending", "document.getElementById('confirm').open && document.getElementById('c-preview').children.length===2")
        await picture("2-confirm")
        _ = await js("document.getElementById('c-no').click()")
        await until("cancel keeps the draft and sends nothing", "!document.querySelector('.msg.sent') && document.querySelector('.row textarea').value.startsWith('こんばんは')")
        _ = await js("document.getElementById('send').click(); document.getElementById('c-yes').click()")
        await until("sent, logged, reach shown", "document.querySelectorAll('.msg.sent').length===1 && document.querySelector('.msg.sent').textContent.includes('sent to 42')")
        await until("draft cleared after sending", "document.querySelectorAll('.row textarea').length===1 && document.querySelector('.row textarea').value===''")
        await until("own message can be voted on once back", "[...document.querySelectorAll('.msg.sent button')].some(b=>b.textContent.startsWith('Vote'))")
        _ = await js("[...document.querySelectorAll('.msg button')].find(b=>b.textContent.startsWith('Vote')).click()")
        await until("vote", "document.querySelector('.msg').textContent.includes('Voted 4')")
        _ = await js(type + "document.getElementById('m-script').click(); set(document.getElementById('script'),'\\\\h見て\\\\![open,x]\\\\e')")
        await until("forbidden tag explained", "document.getElementById('verdict').textContent.includes('allow this tag') && document.getElementById('send').disabled")
        await picture("3-script-dark", dark: true)
        await until("list stays at the newest message", "atEnd()")
        _ = await js(type + "set(document.getElementById('script'),'\\\\h見て\\\\URL[http://a.jp/]\\\\e'); document.getElementById('m-rows').click()")
        await until("script with a link stays a script", "!document.getElementById('script').hidden && document.getElementById('toast').textContent.includes('URL')")
        _ = await js(type + "set(document.getElementById('script'),'\\\\hあ\\\\uい\\\\e'); document.getElementById('m-rows').click()")
        await until("plain script becomes dialogue", "document.querySelectorAll('.row textarea').length===2 && document.querySelectorAll('.row textarea')[1].value==='い'")
        _ = await js(type + "set(document.getElementById('find'),'こたつ')")
        await until("search", "document.querySelectorAll('.msg').length===1")
        _ = await js(type + "set(document.getElementById('find'),''); [...document.querySelectorAll('#views button')][1].click()")
        await until("flagged view", "document.querySelectorAll('.msg').length===1 && document.querySelector('.msg.watch')")
        _ = await js("[...document.querySelectorAll('#views button')][0].click(); document.getElementById('ch1').click()")
        await until("leaving a channel", "document.querySelectorAll('#to option').length===1")
        _ = await js("window.openSettings(); document.getElementById('s-play').value='own'")
        await picture("4-settings")
        _ = await js("document.getElementById('s-yes').click()")
        await until("settings saved", "settings.play==='own' && !document.getElementById('setbox').open")
        let u = await js("try{await fetch('http://127.0.0.1:9/');return 'x'}catch(e){return String(e)}") as? String
        print("page network access: " + (u ?? "?"))
        _ = await js("document.getElementById('conn').click()")
        await until("disconnects", "document.getElementById('state').textContent==='Not connected' && document.getElementById('send').disabled")
        c.window.setContentSize(NSSize(width: 760, height: 560))
        await picture("5-small")
        try? c.toCore?.close(); c.core?.waitUntilExit()
        print(bad == 0 ? "All window checks passed." : "\(bad) window checks FAILED.")
        exit(bad == 0 ? 0 : 1)
    }
}
