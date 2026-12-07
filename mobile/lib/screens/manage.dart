import 'package:flutter/material.dart';

import '../api.dart';
import '../theme.dart';
import '../ui.dart';

/// Thanh tiến độ cho từng chỉ tiêu KPI.
class KpiBars extends StatelessWidget {
  const KpiBars(this.metrics, {super.key});
  final List metrics;

  @override
  Widget build(BuildContext context) => Column(children: [
        for (final m in metrics.cast<Map<String, dynamic>>())
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 6),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Row(children: [
                Expanded(child: Text(m['label'] as String, style: const TextStyle(color: ink))),
                Text(
                  (m['target'] as num) == 0
                      ? '${m['money'] == true ? shortMoney(m['actual']) : m['actual']} · chưa giao'
                      : '${m['money'] == true ? shortMoney(m['actual']) : m['actual']} / ${m['money'] == true ? shortMoney(m['target']) : m['target']}',
                  style: const TextStyle(fontWeight: FontWeight.w600, color: muted, fontSize: 13),
                ),
              ]),
              const SizedBox(height: 6),
              ClipRRect(
                borderRadius: BorderRadius.circular(8),
                child: LinearProgressIndicator(
                  value: ((m['percent'] as num) / 100).clamp(0, 1).toDouble(),
                  minHeight: 8,
                  backgroundColor: line,
                  color: (m['percent'] as num) >= 100 ? green : brand,
                ),
              ),
            ]),
          ),
      ]);
}

class TeamKpiScreen extends StatelessWidget {
  const TeamKpiScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('KPI tháng này')),
        body: Loader<Map<String, dynamic>>(
          load: () => api.get('mobile/v1/kpi'),
          builder: (context, d, reload) => [
            const Section('Cả đội'),
            Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: KpiBars(d['total'] as List)),
            const Section('Theo nhân viên'),
            for (final m in (d['members'] as List).cast<Map<String, dynamic>>())
              ExpansionTile(
                title: Text(m['fullName'] as String),
                childrenPadding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
                children: [KpiBars(m['metrics'] as List)],
              ),
          ],
        ),
      );
}

class ReceivablesScreen extends StatelessWidget {
  const ReceivablesScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Công nợ phải thu')),
        body: Loader<Map<String, dynamic>>(
          load: () => api.get('mobile/v1/receivables'),
          builder: (context, d, reload) {
            final items = (d['items'] as List).cast<Map<String, dynamic>>();
            final today = DateUtils.dateOnly(DateTime.now());
            return [
              AppCard(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  const Text('Tổng còn phải thu', style: TextStyle(color: muted)),
                  Text(money(d['total']), style: const TextStyle(fontSize: 28, fontWeight: FontWeight.w800, color: ink)),
                  const SizedBox(height: 4),
                  Pill('Quá hạn ${money(d['overdue'])}', red),
                ]),
              ),
              if (items.isEmpty) const Empty('Không có hoá đơn còn nợ.'),
              for (final i in items)
                RowCard(
                  leading: IconBadge(Icons.receipt_long, (DateTime.tryParse(i['dueDate'] as String? ?? '')?.isBefore(today) ?? false) ? red : amber),
                  title: i['customer'] as String? ?? '',
                  subtitle: 'HĐ ${i['number'] ?? ''} · hạn ${date(i['dueDate'])}',
                  trailing: Text(money(i['outstanding']), style: const TextStyle(fontWeight: FontWeight.w700)),
                ),
            ];
          },
        ),
      );
}

class ApprovalsScreen extends StatelessWidget {
  const ApprovalsScreen({super.key});

  Future<void> decide(BuildContext context, int id, bool approve, VoidCallback reload) async {
    final note = await askText(context, approve ? 'Ghi chú khi duyệt (không bắt buộc)' : 'Lý do từ chối', required: !approve);
    if (note == null || !context.mounted) return;
    if (await run(context, () => api.post('mobile/v1/approvals/quotes/$id', {'approve': approve, 'note': note}), approve ? 'Đã duyệt.' : 'Đã từ chối.')) reload();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Duyệt chiết khấu')),
        body: Loader<List<Map<String, dynamic>>>(
          load: () => api.list('mobile/v1/approvals'),
          builder: (context, items, reload) => [
            if (items.isEmpty) const Empty('Không có báo giá chờ bạn duyệt.'),
            for (final q in items)
              Card(
                margin: const EdgeInsets.fromLTRB(12, 8, 12, 0),
                child: Padding(
                  padding: const EdgeInsets.all(12),
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Text('${q['number']} · ${q['customer'] ?? ''}', style: Theme.of(context).textTheme.titleMedium),
                    Text('${q['owner'] ?? ''} · ${date(q['quoteDate'])}'),
                    Text('Chiết khấu ${q['discount']}% · tổng ${money(q['total'])}'),
                    if (api.can('Quotes.Edit'))
                      Row(mainAxisAlignment: MainAxisAlignment.end, children: [
                        TextButton(onPressed: () => decide(context, q['id'] as int, false, reload), child: const Text('Từ chối')),
                        FilledButton(onPressed: () => decide(context, q['id'] as int, true, reload), child: const Text('Duyệt')),
                      ]),
                  ]),
                ),
              ),
          ],
        ),
      );
}
