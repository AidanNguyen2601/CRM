import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:intl/date_symbol_data_local.dart';

import 'api.dart';
import 'screens/home.dart';
import 'screens/login.dart';
import 'theme.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await initializeDateFormatting('vi');
  await api.restore();
  runApp(const CrmApp());
}

class CrmApp extends StatelessWidget {
  const CrmApp({super.key});

  @override
  Widget build(BuildContext context) => ListenableBuilder(
        listenable: api,
        builder: (context, _) => MaterialApp(
          // Đổi khoá khi đăng nhập / đăng xuất để bỏ mọi màn hình đang mở của phiên trước
          key: ValueKey(api.me?['id']),
          title: 'CRM',
          debugShowCheckedModeBanner: false,
          theme: appTheme(),
          locale: const Locale('vi'),
          supportedLocales: const [Locale('vi')],
          localizationsDelegates: GlobalMaterialLocalizations.delegates,
          home: api.signedIn ? const HomeShell() : const LoginScreen(),
        ),
      );
}
