import java.awt.*; import java.awt.print.*; import javax.print.*;
public class Receipt implements Printable {
  static final String[] L = {"مطعم التجربة","رقم الفاتورة: 10432","شاورما عربي   2   1.750   3.500","Pepsi   3   0.500   1.500","المجموع          6.250 دينار"};
  public int print(Graphics g, PageFormat f, int i) { if (i > 0) return NO_SUCH_PAGE; g.setFont(new Font("Tahoma", Font.PLAIN, 10)); int y = 90; for (String s : L) { g.drawString(s, 80, y); y += 18; } return PAGE_EXISTS; }
  public static void main(String[] a) throws Exception { PrinterJob j = PrinterJob.getPrinterJob(); for (PrintService s : PrintServiceLookup.lookupPrintServices(null, null)) if (s.getName().equals(a[0])) j.setPrintService(s); j.setJobName("java"); j.setPrintable(new Receipt()); j.print(); }
}
