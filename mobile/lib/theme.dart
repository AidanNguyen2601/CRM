import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

const brand = Color(0xFF3B4FD8);
const brandDark = Color(0xFF1E2A78);
const ink = Color(0xFF111827);
const muted = Color(0xFF6B7280);
const line = Color(0xFFE8EBF3);
const canvas = Color(0xFFF5F6FB);

const green = Color(0xFF059669);
const amber = Color(0xFFD97706);
const red = Color(0xFFDC2626);
const sky = Color(0xFF0284C7);
const violet = Color(0xFF7C3AED);

const heroGradient = LinearGradient(begin: Alignment.topLeft, end: Alignment.bottomRight, colors: [brandDark, brand, Color(0xFF6D6AF0)]);

ThemeData appTheme() {
  final scheme = ColorScheme.fromSeed(seedColor: brand).copyWith(primary: brand, surface: Colors.white, error: red);
  OutlineInputBorder border(Color c, [double w = 1]) => OutlineInputBorder(borderRadius: BorderRadius.circular(14), borderSide: BorderSide(color: c, width: w));
  return ThemeData(
    useMaterial3: true,
    colorScheme: scheme,
    scaffoldBackgroundColor: canvas,
    dividerColor: line,
    appBarTheme: const AppBarTheme(
      backgroundColor: Colors.white,
      surfaceTintColor: Colors.transparent,
      elevation: 0,
      scrolledUnderElevation: 0,
      systemOverlayStyle: SystemUiOverlayStyle.dark,
      titleTextStyle: TextStyle(color: ink, fontSize: 20, fontWeight: FontWeight.w700),
    ),
    inputDecorationTheme: InputDecorationTheme(
      filled: true,
      fillColor: Colors.white,
      contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 14),
      border: border(line),
      enabledBorder: border(line),
      focusedBorder: border(brand, 1.6),
    ),
    filledButtonTheme: FilledButtonThemeData(
      style: FilledButton.styleFrom(
        minimumSize: const Size(64, 48),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
        textStyle: const TextStyle(fontWeight: FontWeight.w600, fontSize: 15),
      ),
    ),
    outlinedButtonTheme: OutlinedButtonThemeData(
      style: OutlinedButton.styleFrom(minimumSize: const Size(64, 44), side: const BorderSide(color: line), shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12))),
    ),
    chipTheme: ChipThemeData(backgroundColor: Colors.white, side: const BorderSide(color: line), shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(20))),
    tabBarTheme: const TabBarThemeData(
      labelColor: brand,
      unselectedLabelColor: muted,
      indicatorSize: TabBarIndicatorSize.label,
      dividerColor: line,
      labelStyle: TextStyle(fontWeight: FontWeight.w700),
    ),
    navigationBarTheme: NavigationBarThemeData(
      backgroundColor: Colors.white,
      surfaceTintColor: Colors.transparent,
      height: 68,
      indicatorColor: brand.withValues(alpha: .12),
      iconTheme: WidgetStateProperty.resolveWith((s) => IconThemeData(color: s.contains(WidgetState.selected) ? brand : muted)),
      labelTextStyle: WidgetStateProperty.resolveWith((s) => TextStyle(fontSize: 12, fontWeight: FontWeight.w600, color: s.contains(WidgetState.selected) ? brand : muted)),
    ),
    floatingActionButtonTheme: const FloatingActionButtonThemeData(backgroundColor: brand, foregroundColor: Colors.white),
    snackBarTheme: SnackBarThemeData(behavior: SnackBarBehavior.floating, shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12))),
  );
}

/// Thẻ trắng bo góc có bóng nhẹ – khối nội dung cơ bản của ứng dụng.
class AppCard extends StatelessWidget {
  const AppCard({super.key, required this.child, this.onTap, this.padding = const EdgeInsets.all(14), this.margin = const EdgeInsets.fromLTRB(16, 10, 16, 0)});
  final Widget child;
  final VoidCallback? onTap;
  final EdgeInsets padding, margin;

  @override
  Widget build(BuildContext context) => Container(
        margin: margin,
        decoration: BoxDecoration(
          color: Colors.white,
          borderRadius: BorderRadius.circular(18),
          boxShadow: const [BoxShadow(color: Color(0x0F1E2A78), blurRadius: 16, offset: Offset(0, 4))],
        ),
        child: Material(
          type: MaterialType.transparency,
          child: InkWell(borderRadius: BorderRadius.circular(18), onTap: onTap, child: Padding(padding: padding, child: child)),
        ),
      );
}

class IconBadge extends StatelessWidget {
  const IconBadge(this.icon, this.color, {super.key, this.size = 42});
  final IconData icon;
  final Color color;
  final double size;

  @override
  Widget build(BuildContext context) => Container(
        width: size,
        height: size,
        decoration: BoxDecoration(color: color.withValues(alpha: .12), borderRadius: BorderRadius.circular(size / 3)),
        child: Icon(icon, color: color, size: size * .52),
      );
}

class Pill extends StatelessWidget {
  const Pill(this.text, this.color, {super.key});
  final String text;
  final Color color;

  @override
  Widget build(BuildContext context) => Container(
        padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 3),
        decoration: BoxDecoration(color: color.withValues(alpha: .12), borderRadius: BorderRadius.circular(20)),
        child: Text(text, style: TextStyle(color: color, fontSize: 12, fontWeight: FontWeight.w600)),
      );
}

/// Chữ viết tắt của tên (bỏ qua loại hình doanh nghiệp) trên nền màu ổn định theo tên.
class Initials extends StatelessWidget {
  const Initials(this.name, {super.key, this.size = 44, this.onDark = false});
  final String name;
  final double size;
  final bool onDark;

  static String of(String name) {
    final words = name.replaceAll(RegExp(r'\(.*?\)'), '').split(RegExp(r'\s+')).where((w) => w.isNotEmpty).toList();
    if (words.isEmpty) return '?';
    final tail = words.length > 1 ? words.sublist(words.length - 2) : words;
    return tail.map((w) => w.characters.first.toUpperCase()).join();
  }

  @override
  Widget build(BuildContext context) {
    const palette = [brand, green, amber, sky, violet, Color(0xFFDB2777), Color(0xFF0D9488)];
    final color = palette[name.codeUnits.fold(0, (a, b) => a + b) % palette.length];
    return Container(
      width: size,
      height: size,
      alignment: Alignment.center,
      decoration: BoxDecoration(shape: BoxShape.circle, color: onDark ? Colors.white.withValues(alpha: .18) : color.withValues(alpha: .13)),
      child: Text(of(name), style: TextStyle(color: onDark ? Colors.white : color, fontWeight: FontWeight.w700, fontSize: size * .34)),
    );
  }
}

/// Dòng danh sách dạng thẻ: hình đầu dòng, tiêu đề, mô tả, phần bổ sung và phần cuối.
class RowCard extends StatelessWidget {
  const RowCard({super.key, required this.leading, required this.title, this.subtitle, this.footer, this.trailing, this.onTap});
  final Widget leading;
  final String title;
  final String? subtitle;
  final Widget? footer, trailing;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) => AppCard(
        onTap: onTap,
        child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
          leading,
          const SizedBox(width: 12),
          Expanded(
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(title, style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 15, color: ink)),
              if (subtitle != null && subtitle!.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 3), child: Text(subtitle!, style: const TextStyle(color: muted, fontSize: 13))),
              if (footer != null) Padding(padding: const EdgeInsets.only(top: 8), child: footer),
            ]),
          ),
          if (trailing != null) Padding(padding: const EdgeInsets.only(left: 8), child: trailing),
        ]),
      );
}
