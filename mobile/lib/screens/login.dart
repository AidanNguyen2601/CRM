import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../api.dart';
import '../theme.dart';

class LoginScreen extends StatefulWidget {
  const LoginScreen({super.key});

  @override
  State<LoginScreen> createState() => _LoginScreenState();
}

class _LoginScreenState extends State<LoginScreen> {
  final server = TextEditingController(text: api.server);
  final username = TextEditingController();
  final password = TextEditingController();
  final code = TextEditingController();
  bool needCode = false;
  bool hidden = true;
  bool showServer = false;
  bool busy = false;
  String? error;

  Future<void> submit() async {
    if (username.text.trim().isEmpty || password.text.isEmpty) {
      setState(() => error = 'Nhập tên đăng nhập và mật khẩu.');
      return;
    }
    setState(() {
      busy = true;
      error = null;
    });
    try {
      await api.login(server.text, username.text.trim(), password.text, needCode ? code.text.trim() : null);
    } on ApiException catch (e) {
      if (!mounted) return;
      setState(() {
        if (e.code == 'two_factor_required') needCode = true;
        error = e.message;
      });
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => AnnotatedRegion<SystemUiOverlayStyle>(
        value: SystemUiOverlayStyle.light,
        child: Scaffold(
          body: Container(
            decoration: const BoxDecoration(gradient: heroGradient),
            child: SafeArea(
              child: Center(
                child: SingleChildScrollView(
                  padding: const EdgeInsets.all(20),
                  child: Column(children: [
                    Container(
                      width: 76,
                      height: 76,
                      decoration: BoxDecoration(color: Colors.white.withValues(alpha: .16), borderRadius: BorderRadius.circular(24)),
                      child: const Icon(Icons.trending_up_rounded, color: Colors.white, size: 44),
                    ),
                    const SizedBox(height: 14),
                    const Text('CRM', style: TextStyle(color: Colors.white, fontSize: 30, fontWeight: FontWeight.w800, letterSpacing: 2)),
                    const Text('Quản lý khách hàng mọi lúc, mọi nơi', style: TextStyle(color: Colors.white70)),
                    const SizedBox(height: 28),
                    Container(
                      padding: const EdgeInsets.all(20),
                      decoration: BoxDecoration(color: Colors.white, borderRadius: BorderRadius.circular(26)),
                      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                        const Text('Đăng nhập', style: TextStyle(fontSize: 22, fontWeight: FontWeight.w700, color: ink)),
                        const SizedBox(height: 16),
                        TextField(
                          controller: username,
                          autocorrect: false,
                          textInputAction: TextInputAction.next,
                          decoration: const InputDecoration(labelText: 'Tên đăng nhập', prefixIcon: Icon(Icons.person_outline)),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: password,
                          obscureText: hidden,
                          onSubmitted: (_) => submit(),
                          decoration: InputDecoration(
                            labelText: 'Mật khẩu',
                            prefixIcon: const Icon(Icons.lock_outline),
                            suffixIcon: IconButton(icon: Icon(hidden ? Icons.visibility_outlined : Icons.visibility_off_outlined), onPressed: () => setState(() => hidden = !hidden)),
                          ),
                        ),
                        if (needCode) ...[
                          const SizedBox(height: 12),
                          TextField(controller: code, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Mã xác thực 2 lớp', prefixIcon: Icon(Icons.shield_outlined))),
                        ],
                        if (error != null) Padding(padding: const EdgeInsets.only(top: 12), child: Text(error!, style: const TextStyle(color: red))),
                        const SizedBox(height: 18),
                        FilledButton(
                          onPressed: busy ? null : submit,
                          child: busy ? const SizedBox(width: 22, height: 22, child: CircularProgressIndicator(strokeWidth: 2.4, color: Colors.white)) : const Text('Đăng nhập'),
                        ),
                        if (showServer) ...[
                          const SizedBox(height: 12),
                          TextField(controller: server, autocorrect: false, keyboardType: TextInputType.url, decoration: const InputDecoration(labelText: 'Địa chỉ CRM', prefixIcon: Icon(Icons.dns_outlined))),
                        ],
                      ]),
                    ),
                    TextButton(
                      onPressed: () => setState(() => showServer = !showServer),
                      child: Text(showServer ? 'Ẩn cấu hình máy chủ' : 'Cấu hình máy chủ', style: const TextStyle(color: Colors.white70)),
                    ),
                  ]),
                ),
              ),
            ),
          ),
        ),
      );
}
