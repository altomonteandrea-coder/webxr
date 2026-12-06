from reportlab.lib.pagesizes import A4
from reportlab.lib.units import cm
from reportlab.pdfgen import canvas
from reportlab.graphics.barcode.qr import QrCodeWidget
from reportlab.graphics.shapes import Drawing
from reportlab.graphics import renderPDF

c = canvas.Canvas("QR_scrivania1_grande.pdf", pagesize=A4)
W, H = A4
for testo in ["scrivania1", "scrivania2"]:
    lato = 18 * cm
    w = QrCodeWidget(testo, barBorder=0)
    x0, y0, x1, y1 = w.getBounds()
    d = Drawing(lato, lato, transform=[lato/(x1-x0), 0, 0, lato/(y1-y0), 0, 0])
    d.add(w)
    renderPDF.draw(d, c, (W-lato)/2, (H-lato)/2 + 1.5*cm)
    c.setFont("Helvetica", 16)
    c.drawCentredString(W/2, 3*cm, f"{testo}  -  lato 18 cm  (stampare al 100%, senza adattare)")
    c.showPage()
c.save()
