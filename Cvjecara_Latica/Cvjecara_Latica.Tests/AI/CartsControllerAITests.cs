using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Cvjecara_Latica.Controllers;
using Cvjecara_Latica.Data;
using Cvjecara_Latica.Models;
using Cvjecara_Latica.Services;
using Cvjecara_Latica.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Cvjecara_Latica.Tests
{
    /// <summary>
    /// Testovi koji ubijaju preživjele Stryker.NET mutante klase CartsController.
    ///
    /// Ekvivalentni mutanti, za koje namjerno nema testa:
    ///
    /// Mutant 4a (linija 131, obrisan _context.Update): originalCart je učitan upitom s praćenjem, pa EF Core
    /// sam otkriva promjenu količine i SaveChangesAsync je snima. Snimljeni rezultat je isti.
    ///
    /// Mutant 6 (linija 278, total &lt; 0 u total &lt;= 0): razlika postoji samo za total == 0,
    /// a tada se izvršava total = 0, što ne mijenja vrijednost.
    ///
    /// Mutant 7 (linija 249, &lt; u &lt;=): razlika postoji samo za datum tačno za dva dana u 00:00:00,
    /// a taj datum u oba slučaja odbija uslov deliveryDate.Hour &lt; 9.
    /// </summary>
    [TestClass]
    [TestCategory("CartsController-Mutanti")]
    public class CartsControllerMutantiTests
    {
        private const string KorisnikId = "korisnik-1";
        private const string DrugiKorisnikId = "korisnik-2";
        private const string PromoKod = "POPUST-1";

        private ApplicationDbContext _context = null!;
        private CartsController _controller = null!;

        [TestInitialize]
        public void Postavi()
        {
            _context = TestDbContextFactory.Kreiraj();

            var identitet = new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.NameIdentifier, KorisnikId) }, "TestAuth");
            var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identitet) };

            var tempDataMock = new Mock<ITempDataProvider>();
            tempDataMock
                .Setup(p => p.LoadTempData(It.IsAny<HttpContext>()))
                .Returns(new Dictionary<string, object>());

            _controller = new CartsController(_context, new Mock<IEmailService>().Object)
            {
                ControllerContext = new ControllerContext { HttpContext = httpContext },
                TempData = new TempDataDictionary(httpContext, tempDataMock.Object)
            };
        }

        [TestCleanup]
        public void Ocisti()
        {
            _controller.Dispose();
            _context.Dispose();
        }

        // ---------- Mutant 1, linija 286: originalTotal - total u originalTotal + total ----------

        [TestMethod]
        [DataRow(DiscountType.AmountOff, 5.0, 5.0)]       // 20 - 15 = 5   (mutant: 35)
        [DataRow(DiscountType.PercentageOff, 25.0, 5.0)]  // 20 - 15 = 5   (mutant: 35)
        public async Task Mutant1_Linija286_SubmitOrder_SavedAmountJeRazlikaCijena(
            DiscountType tip, double iznosPopusta, double ocekivanaUsteda)
        {
            // Arrange
            DodajStavku(KorisnikId, DodajProizvod(cijena: 20), kolicina: 1);
            DodajPopust(tip, iznosPopusta);

            // Act
            await PosaljiNarudzbu(PromoKod);

            // Assert
            Assert.AreEqual(ocekivanaUsteda, (double)_controller.TempData["SavedAmount"]!, 0.001);
        }

        // ---------- Mutant 2, linija 197: && u || ----------

        [TestMethod]
        public void Mutant2_Linija197_AddToCart_DrugiProizvodIstogKorisnika_DodajeNovuStavku()
        {
            // Arrange - tačan je samo uslov za korisnika
            var proizvodUKorpi = DodajProizvod();
            var noviProizvod = DodajProizvod();
            DodajStavku(KorisnikId, proizvodUKorpi, kolicina: 1);

            // Act
            _controller.AddToCart(noviProizvod.ProductID);

            // Assert
            Assert.AreEqual(2, _context.Cart.Count());
            Assert.AreEqual(1, _context.Cart.Single(c => c.ProductID == proizvodUKorpi.ProductID).ProductQuantity);
            Assert.AreEqual(1, _context.Cart.Single(c => c.ProductID == noviProizvod.ProductID).ProductQuantity);
        }

        [TestMethod]
        public void Mutant2_Linija197_AddToCart_IstiProizvodDrugogKorisnika_NeMijenjaTudjuStavku()
        {
            // Arrange - tačan je samo uslov za proizvod
            var proizvod = DodajProizvod();
            DodajStavku(DrugiKorisnikId, proizvod, kolicina: 3);

            // Act
            _controller.AddToCart(proizvod.ProductID);

            // Assert
            Assert.AreEqual(2, _context.Cart.Count());
            Assert.AreEqual(3, _context.Cart.Single(c => c.PersonID == DrugiKorisnikId).ProductQuantity);
            Assert.AreEqual(1, _context.Cart.Single(c => c.PersonID == KorisnikId).ProductQuantity);
        }

        // ---------- Mutant 3, linija 429: item.ProductQuantity ?? 1 u 1 ----------

        [TestMethod]
        public async Task Mutant3_Linija429_SubmitOrderFinal_KolicinaDva_PrenosiSeUStavkuNarudzbe()
        {
            // Arrange - 2 je najmanja količina koja se razlikuje od mutantove vrijednosti 1
            DodajStavku(KorisnikId, DodajProizvod(cijena: 20), kolicina: 2);

            // Act
            await _controller.SubmitOrderFinal("Ime Prezime", "Sarajevo", "Adresa 1", "061111222",
                "Delivery", 40.0, null, ValidanDatumIsporuke());

            // Assert
            Assert.AreEqual(2, _context.ProductOrders.Single().ProductQuantity);
        }

        // ---------- Mutant 4b, linija 132: obrisan await _context.SaveChangesAsync() ----------

        [TestMethod]
        public async Task Mutant4b_Linija132_EditPost_NovaKolicinaJeSnimljenaUBazu()
        {
            // Arrange
            var stavka = DodajStavku(KorisnikId, DodajProizvod(), kolicina: 1);
            var izmjena = new Cart { CartID = stavka.CartID, ProductQuantity = 2 };

            // Act
            await _controller.Edit(stavka.CartID, izmjena);

            // Assert - bez praćenih objekata upit mora vratiti vrijednost iz baze, a ne iz memorije konteksta
            _context.ChangeTracker.Clear();
            Assert.AreEqual(2, _context.Cart.Single().ProductQuantity);
        }

        // ---------- Mutant 5, linija 293: poruka u prazan string ----------

        [TestMethod]
        public async Task Mutant5_Linija293_SubmitOrder_NevazeciPromoKod_PostavljaTacnuPoruku()
        {
            // Arrange
            DodajStavku(KorisnikId, DodajProizvod(), kolicina: 1);

            // Act
            await PosaljiNarudzbu("NEPOSTOJI");

            // Assert
            Assert.AreEqual(
                "The entered promo code is not valid or has already been used.",
                (string?)_controller.TempData["DiscountMessage"]);
        }

        // ---------- pomoćne metode ----------

        private static DateTime ValidanDatumIsporuke() => DateTime.Today.AddDays(3).AddHours(10);

        private Task<IActionResult> PosaljiNarudzbu(string promoKod) =>
            _controller.SubmitOrder("Ime Prezime", "Sarajevo", "Adresa 1", "061111222",
                ValidanDatumIsporuke(), promoKod);

        private Product DodajProizvod(double cijena = 5.5)
        {
            var proizvod = new Product
            {
                Name = "Ruža",
                ImageUrl = "ruza.jpg",
                Price = cijena,
                Stock = 10,
                Category = "Cvijeće",
                Description = "Crvena ruža za test",
                productType = "Single",
                Color = "Crvena"
            };
            _context.Products.Add(proizvod);
            _context.SaveChanges();
            return proizvod;
        }

        private Cart DodajStavku(string vlasnikId, Product proizvod, int? kolicina)
        {
            var stavka = new Cart
            {
                ProductID = proizvod.ProductID,
                PersonID = vlasnikId,
                ProductQuantity = kolicina
            };
            _context.Cart.Add(stavka);
            _context.SaveChanges();
            return stavka;
        }

        private void DodajPopust(DiscountType tip, double iznos)
        {
            _context.Discounts.Add(new Discount
            {
                DiscountCode = PromoKod,
                PersonID = KorisnikId,
                DiscountType = tip,
                DiscountAmount = iznos,
                DiscountBegins = DateTime.Today
            });
            _context.SaveChanges();
        }
    }
}
