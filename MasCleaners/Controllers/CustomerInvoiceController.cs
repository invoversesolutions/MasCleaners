using MasCleaners.Interfaces;
using MasCleaners.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.VisualStudio.Web.CodeGenerators.Mvc.Templates.Blazor;
using Syncfusion.DocIO;
using Syncfusion.DocIO.DLS;
using Syncfusion.DocIORenderer;
using Syncfusion.Pdf;
using System.Globalization;
namespace MasCleaners.Controllers
{
    [Authorize(Roles = StaticRoles.Role_Customer)]
    public class CustomerInvoiceController : Controller
    {
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly ILogger<CustomerInvoiceController> _logger;
        private readonly IUnitOfWork _unitOfWork;
        private readonly UserManager<ApplicationUser> _userManager;

        public CustomerInvoiceController(
    IUnitOfWork unitOfWork,
    ILogger<CustomerInvoiceController> logger,
    UserManager<ApplicationUser> userManager,
    IWebHostEnvironment webHostEnvironment)
        {
            _unitOfWork = unitOfWork;
            _logger = logger;
            _userManager = userManager;
            _webHostEnvironment = webHostEnvironment;
        }
        // GET: Invoice/PrintPdf/123
        [HttpGet]
        public async Task<IActionResult> PrintPdf(int id)
        {
            if (id <= 0)
                return BadRequest();

            try
            {
                var invoice = await _unitOfWork.Invoice.GetAsync(
                    x => x.BookingId == id,
                    includeProperties: "Customer,Booking,InvoiceItems");

                if (invoice == null)
                    return NotFound();

                var pdf = BuildInvoicePdf(invoice);

                // Display the PDF in the browser.
                Response.Headers["Content-Disposition"] =
                    $"inline; filename=\"{pdf.FileName}\"";

                return File(pdf.PdfBytes, "application/pdf");
            }
            catch (FileNotFoundException ex)
            {
                _logger.LogError(
                    ex,
                    "Invoice template not found for invoice {InvoiceId}.",
                    id);

                TempData["Error"] =
                    "The invoice template could not be found.";

                return RedirectToAction(nameof(Details), new { id });
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to generate PDF for invoice {InvoiceId}.",
                    id);

                TempData["Error"] =
                    "An error occurred while generating the invoice PDF.";

                return RedirectToAction(nameof(Details), new { id });
            }
        }

        private (byte[] PdfBytes, string FileName) BuildInvoicePdf(Invoice invoice)
        {
            var templatePath = Path.Combine(
                _webHostEnvironment.WebRootPath,
                "exports",
                "invoice-template.docx");

            if (!System.IO.File.Exists(templatePath))
            {
                throw new FileNotFoundException(
                    "The invoice template could not be found.",
                    templatePath);
            }

            using var templateStream = new FileStream(
                templatePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);

            using var document = new WordDocument(
                templateStream,
                FormatType.Docx);

            ReplaceInvoicePlaceholders(document, invoice);

            InsertInvoiceItemsTable(document, invoice);

            using var renderer = new DocIORenderer();

            using PdfDocument pdfDocument =
                renderer.ConvertToPDF(document);

            using var outputStream = new MemoryStream();

            pdfDocument.Save(outputStream);

            var safeCustomerName =
                MakeSafeFileName(invoice.CustomerName);

            var fileName =
                $"Invoice_{invoice.InvoiceNumber}_{safeCustomerName}.pdf";

            return (
                outputStream.ToArray(),
                fileName
            );
        }
        private static void ReplaceInvoicePlaceholders(
    WordDocument document,
    Invoice invoice)
        {
            var culture = new CultureInfo("en-ZA");

            var placeholders = new Dictionary<string, string>
            {
                // Invoice information
                ["xx_invoice"] =
                    invoice.InvoiceNumber ?? string.Empty,

                ["xx_date"] =
                    invoice.InvoiceDate.ToLocalTime()
                        .ToString("dd MMMM yyyy", culture),

                ["xx_reference"] =
                    invoice.Booking?.BookingReference ?? "N/A",

                ["xx_status"] =
                    invoice.PaymentStatus.ToString(),

                // Customer snapshot
                ["xx_name"] =
                    invoice.CustomerName ?? string.Empty,

                ["xx_email"] =
                    invoice.CustomerEmail ?? "N/A",

                ["xx_number"] =
                    invoice.CustomerPhone ?? "N/A",

                ["xx_vat"] =
                    invoice.CustomerVatNumber ?? "N/A",

                // Financial totals
                ["xx_subtoal"] =
                    FormatInvoiceCurrency(invoice.SubtotalAmount),

                ["xx_vattotal"] =
                    FormatInvoiceCurrency(invoice.VatAmount),

                ["xx_total"] =
                    FormatInvoiceCurrency(invoice.TotalAmount)
            };

            foreach (var placeholder in placeholders)
            {
                document.Replace(
                    placeholder.Key,
                    placeholder.Value,
                    true,
                    true);
            }
        }

        private static void InsertInvoiceItemsTable(
         WordDocument document,
         Invoice invoice)
        {
            var items = invoice.InvoiceItems?
                .OrderBy(x => x.Id)
                .ToList() ?? new List<InvoiceItem>();

            var table = new WTable(document);

            // Header + item rows.
            table.ResetCells(items.Count + 1, 6);

            string[] headers =
            {
        "Description",
        "Qty",
        "Unit Price (ZAR)",
        "Discount (ZAR)",
        "VAT (ZAR)",
        "Total (ZAR)"
    };

            // =====================================================
            // TABLE HEADER
            // =====================================================

            for (int column = 0; column < headers.Length; column++)
            {
                AddInvoiceTableText(
                    table.Rows[0].Cells[column],
                    headers[column],
                    7.5f,
                    true);
            }

            table.Rows[0].IsHeader = true;

            // =====================================================
            // INVOICE ITEMS
            // =====================================================

            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var row = table.Rows[i + 1];

                AddInvoiceTableText(
                    row.Cells[0],
                    item.Description);

                AddInvoiceTableText(
                    row.Cells[1],
                    item.Quantity.ToString(
                        "0.###",
                        new CultureInfo("en-ZA")));

                AddInvoiceTableText(
                    row.Cells[2],
                    FormatInvoiceCurrency(item.UnitPriceInclusive));

                AddInvoiceTableText(
                    row.Cells[3],
                    FormatInvoiceCurrency(item.DiscountAmount));

                AddInvoiceTableText(
                    row.Cells[4],
                    FormatInvoiceCurrency(item.VatAmount));

                AddInvoiceTableText(
                    row.Cells[5],
                    FormatInvoiceCurrency(item.LineTotal));
            }

            // =====================================================
            // REPLACE WORD TABLE MARKER
            // =====================================================

            var bodyPart = new TextBodyPart(document);

            bodyPart.BodyItems.Add(table);

            document.Replace(
                "<<table>>",
                bodyPart,
                true,
                true);
        }

        private static void AddInvoiceTableText(
        WTableCell cell,
        string value,
        float fontSize = 7.5f,
        bool bold = false)
        {
            var paragraph = cell.AddParagraph();

            var text = paragraph.AppendText(value ?? string.Empty);

            text.CharacterFormat.FontSize = fontSize;
            text.CharacterFormat.Bold = bold;
            text.CharacterFormat.FontName = "Arial";
        }
        private static string FormatInvoiceCurrency(decimal amount)
        {
            return $"R {amount.ToString("N2", new CultureInfo("en-ZA"))}";
        }

        private static string MakeSafeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "Customer";

            var invalidCharacters = Path.GetInvalidFileNameChars();

            var safeName = new string(
                value.Where(c => !invalidCharacters.Contains(c))
                     .ToArray());

            return string.Join(
                "_",
                safeName.Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries));
        }
    }
}
