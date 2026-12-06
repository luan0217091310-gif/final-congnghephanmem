"""Playwright against a local SaigonBite demo database with seeded accounts."""

import csv
import io
import json
import os
import re
import secrets
import sys
import unittest
from datetime import datetime
from pathlib import Path
from urllib.parse import quote, urlparse

from playwright.sync_api import expect, sync_playwright


BASE = os.environ.get("SAIGONBITE_BROWSER_BASE", "http://127.0.0.1:5100").rstrip("/")
DEMO_PASSWORD = "Passw0rd!"
TEST_PASSWORD = "SampleTest#2026"
TEST_IDS = {
    "test_bilingual_responsive_core_pages": "T-217",
    "test_local_registration_profile_and_session_revocation": "T-218",
    "test_tourist_registration_populates_checkout_and_uses_tourist_methods": "T-219",
    "test_checkout_retry_kitchen_shipper_and_reports": "T-220",
    "test_dashboard_filters_date_and_hub": "T-221",
    "test_figma_menu_basket_checkout_and_map": "T-226",
    "test_utilization_csv_matches_selected_period": "T-228",
    "test_edit_reports_discontinued_dish": "T-229",
    "test_mobile_navigation_by_role": "T-230",
    "test_admin_hub_pin_and_own_profile": "T-231",
    "test_catalog_presentation_is_customer_visible": "T-233",
    "test_catalog_rename_keeps_presentation_fields": "T-234",
    "test_order_and_kitchen_keep_catalog_name_at_sale": "T-235",
    "test_kitchen_refresh_preserves_rejection_draft": "T-236",
    "test_only_admin_switches_heavy_rain": "T-239",
    "test_landing_page_for_visitors": "T-244",
    "test_forgot_password_with_simulated_sms_code": "T-255",
    "test_delivery_report_and_csv": "T-256",
}
if urlparse(BASE).hostname not in {"localhost", "127.0.0.1", "::1"}:
    raise ValueError("Run this suite against a local demo database.")


class BrowserWorkflows(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.playwright = sync_playwright().start()
        cls.browser = cls.playwright.chromium.launch()

    @classmethod
    def tearDownClass(cls):
        cls.browser.close()
        cls.playwright.stop()

    def setUp(self):
        self.contexts = []

    def tearDown(self):
        for context in self.contexts:
            context.close()

    def page(self, width=1366):
        context = self.browser.new_context(viewport={"width": width, "height": 900})
        context.route("https://tile.openstreetmap.org/**", lambda route: route.abort())
        self.contexts.append(context)
        page = context.new_page()
        page.set_default_timeout(6000)
        page.on("dialog", lambda dialog: dialog.accept())
        return page

    def visit(self, page, route):
        response = page.goto(BASE + route)
        self.assertEqual(response.status, 200, route)

    def submit(self, page, action):
        page.locator(f'form[action*="{action}"]').locator('button[type="submit"]').first.click()

    def sign_in(self, page, username, password=DEMO_PASSWORD, account_type=""):
        self.visit(page, "/Account/Login")
        page.locator("#AccountType").select_option(account_type)
        page.locator("#UserName").fill(username)
        page.locator("#Password").fill(password)
        self.submit(page, "/Account/Login")
        expect(page.locator('form[action="/Account/Logout"]')).to_have_count(1)
        destination = {"admin": r"/Dashboard$", "Kitchen D1": r"/Kitchen$", "Shipper One": r"/Deliveries$"}
        expect(page).to_have_url(re.compile(destination.get(username, r"/Menu(?:/Hub/\d+)?$")))

    def hub_route(self, page):
        self.visit(page, "/Menu")
        path = page.locator('main a[href^="/Menu/Hub/"]').first.get_attribute("href")
        return path.rsplit("/", 1)[-1]

    def verify(self, page):
        expect(page).to_have_url(re.compile(r"/Account/Verify$"))
        code = page.locator("main form strong").inner_text().strip()
        self.assertRegex(code, r"^[0-9]{6}$")
        page.locator("#Code").fill("123456" if code != "123456" else "654321")
        self.submit(page, "/Account/Verify")
        expect(page.locator("main form")).to_contain_text("incorrect")
        page.locator("#Code").fill(code)
        self.submit(page, "/Account/Verify")
        expect(page).to_have_url(re.compile(r"/Menu$"))

    def set_checkout_pin(self, page, latitude="10.802978", longitude="106.7036"):
        manual = page.locator("[data-manual-pin]")
        if manual.get_attribute("open") is None:
            manual.locator("summary").click()
        page.locator("#Latitude").fill(latitude)
        page.locator("#Longitude").fill(longitude)

    def checkout(self, page, payment="Cod", decline=False):
        self.visit(page, "/Orders/Checkout/1")
        item = page.locator('input[name^="Items["]').first
        item.fill("4")
        page.locator("#Address").fill("Test delivery point in District 1")
        self.set_checkout_pin(page)
        page.get_by_role("button", name="Calculate total", exact=True).click()
        method = page.locator(f'input[name="PaymentMethod"][value="{payment}"]')
        expect(method).to_be_visible()
        method.check()
        if decline:
            page.locator("#SimulateDecline").check()
        page.get_by_role("button", name="Place order", exact=True).click()
        expect(page).to_have_url(re.compile(r"/Orders/Detail/[0-9]+$"))
        return page.url.rsplit("/", 1)[-1]

    def test_local_registration_profile_and_session_revocation(self):
        customer = self.page()
        self.visit(customer, "/Account/Register")
        phone = "07" + f"{secrets.randbelow(10**8):08d}"
        name = "QA local " + phone[-6:]
        customer.locator("#DisplayName").fill(name)
        customer.locator("#Phone").fill(phone)
        customer.locator("#Password").fill(TEST_PASSWORD)
        self.submit(customer, "/Account/Register")
        self.verify(customer)
        self.visit(customer, "/Account/Profile")
        expect(customer.locator("main p").filter(has_text=phone)).to_be_visible()
        customer.locator("#DisplayName").fill(name + " updated")
        self.submit(customer, "/Account/Profile")
        expect(customer.locator("#DisplayName")).to_have_value(name + " updated")
        expect(customer.locator("main p").filter(has_text="Local customer")).to_be_visible()
        customer.goto(BASE + "/Users")
        expect(customer).to_have_url(re.compile(r"/Account/Denied"))

        admin = self.page()
        self.sign_in(admin, "admin")
        self.visit(admin, "/Users")
        row = admin.get_by_role("row").filter(has_text=name + " updated")
        row.locator("form button").click()
        expect(row).to_contain_text("Inactive")
        customer.goto(BASE + "/Account/Profile")
        expect(customer).to_have_url(re.compile(r"/Account/Login"))
        row.locator("form button").click()
        expect(row).to_contain_text("Active")
        self.sign_in(customer, phone, TEST_PASSWORD, "Local")

    def test_tourist_registration_populates_checkout_and_uses_tourist_methods(self):
        tourist = self.page()
        self.visit(tourist, "/Account/Register?role=ForeignTourist")
        passport = "Q" + secrets.token_hex(3).upper()
        for key, value in {
            "DisplayName": "QA tourist " + passport, "Passport": passport, "Email": "qa@example.test",
            "Nationality": "Japan", "Hotel": "Demo Hotel", "Room": "402", "Password": TEST_PASSWORD
        }.items():
            tourist.locator(f"#{key}").fill(value)
        self.submit(tourist, "/Account/Register")
        self.verify(tourist)
        self.visit(tourist, "/Orders/Checkout/1")
        expect(tourist.locator("#Hotel")).to_have_value("Demo Hotel")
        expect(tourist.locator("#Room")).to_have_value("402")
        tourist.locator('input[name^="Items["]').first.fill("4")
        self.set_checkout_pin(tourist)
        tourist.get_by_role("button", name="Calculate total", exact=True).click()
        expect(tourist.locator('input[name="PaymentMethod"]').first).to_be_visible()
        self.assertEqual(tourist.locator('input[name="PaymentMethod"]').evaluate_all("options => options.map(option => option.value)"),
                         ["ApplePay", "PayPal", "Cod"])

    def test_checkout_retry_kitchen_shipper_and_reports(self):
        customer = self.page()
        self.sign_in(customer, "Local Customer")
        order_id = self.checkout(customer, payment="MoMo", decline=True)
        detail = "/Orders/Detail/" + order_id
        expect(customer.get_by_text("Declined", exact=True)).to_be_visible()
        self.submit(customer, "/Orders/RetryPayment/" + order_id)
        expect(customer.get_by_text("Payment confirmed.", exact=True)).to_be_visible()

        kitchen = self.page()
        self.sign_in(kitchen, "Kitchen D1")
        self.visit(kitchen, "/Kitchen")
        for target in ("Confirmed", "Preparing", "Ready"):
            form = kitchen.locator(f'form[action="/Kitchen/Advance/{order_id}"]')
            expect(form.locator('input[name="target"]')).to_have_value(target)
            form.locator("button").click()
        expect(kitchen.locator(f'form[action="/Kitchen/Advance/{order_id}"]')).to_have_count(0)

        admin = self.page()
        self.sign_in(admin, "admin")
        self.visit(admin, "/Deliveries")
        assignment = admin.locator(f'form[action="/Deliveries/Assign/{order_id}"]')
        assignment.locator("select").select_option(label="Shipper One")
        assignment.locator("button").click()

        shipper = self.page()
        self.sign_in(shipper, "Shipper One")
        self.visit(shipper, "/Deliveries")
        self.submit(shipper, "/Deliveries/PickUp/" + order_id)
        self.submit(shipper, "/Deliveries/Deliver/" + order_id)
        self.visit(customer, detail)
        expect(customer.locator('.sb-order-timeline li.is-current')).to_contain_text("Delivered")
        expect(customer.locator('[data-destination-lat]')).to_have_attribute('data-destination-lat', '10.802978')
        self.visit(admin, "/Reports/Revenue")
        expect(admin.locator("main h1")).to_contain_text(re.compile("revenue", re.IGNORECASE))
        self.visit(admin, "/Reports/Utilization")
        expect(admin.locator("main h1")).to_contain_text("Hub utilization")

    def test_bilingual_responsive_core_pages(self):
        customer = self.page()
        self.sign_in(customer, "Local Customer")
        hub = self.hub_route(customer)
        order_id = self.checkout(customer)
        admin = self.page()
        self.sign_in(admin, "admin")
        public = self.page()
        scenes = [
            (public, "/Account/Register", "Create customer account", "Tạo tài khoản khách hàng"),
            (public, "/Account/Register?role=ForeignTourist", "Create customer account", "Tạo tài khoản khách hàng"),
            (customer, f"/Menu/Hub/{hub}", None, None),
            (customer, f"/Orders/Checkout/{hub}", "Confirm your order", "Xác nhận đơn hàng"),
            (customer, "/Orders", "My orders", "Đơn của tôi"),
            (customer, f"/Orders/Detail/{order_id}", "Order", "Đơn"),
            (admin, "/Reports/Revenue", "Revenue", "Doanh thu"),
            (admin, "/Reports/Utilization", "Hub utilization", "Công suất bếp"),
            (admin, "/Reports/Delivery", "On-time delivery", "Giao hàng đúng giờ"),
            (public, "/Account/ForgotPassword", "Reset your password", "Đặt lại mật khẩu"),
        ]
        for width in (360, 768, 1366):
            for page, route, english, vietnamese in scenes:
                page.set_viewport_size({"width": width, "height": 900})
                self.visit(page, route)
                for language, heading in (("en", english), ("vi", vietnamese)):
                    toggle = page.locator('[data-topnav-toggle]')
                    if toggle.is_visible() and toggle.get_attribute("aria-expanded") == "false":
                        toggle.click()
                    page.locator(f'form.sb-lang button[value="{language}"]').click()
                    expect(page.locator("html")).to_have_attribute("lang", language)
                    page.wait_for_load_state("load")
                    page.evaluate("document.fonts.ready.then(() => true)")
                    if heading:
                        expect(page.locator("main h1")).to_contain_text(re.compile(heading, re.IGNORECASE))
                    if route.startswith("/Orders/Detail/"):
                        expect(page.locator('section[aria-labelledby="order-progress"]')).to_contain_text(
                            "Placed" if language == "en" else "Đã đặt")
                    geometry = page.evaluate("({scroll: document.documentElement.scrollWidth, width: document.documentElement.clientWidth})")
                    self.assertLessEqual(geometry["scroll"], geometry["width"] + 1, (width, route, language, geometry))

        self.visit(public, "/Account/Register")
        public.locator("#DisplayName").fill("QA invalid phone")
        public.locator("#Phone").fill("0123456789")
        public.locator("#Password").fill(TEST_PASSWORD)
        self.submit(public, "/Account/Register")
        expect(public.locator('[data-valmsg-for="Phone"]')).to_contain_text("Nhập 10 chữ số")

    def test_forgot_password_with_simulated_sms_code(self):
        customer = self.page()
        self.visit(customer, "/Account/Register")
        phone = "05" + f"{secrets.randbelow(10**8):08d}"
        customer.locator("#DisplayName").fill("QA reset " + phone[-6:])
        customer.locator("#Phone").fill(phone)
        customer.locator("#Password").fill(TEST_PASSWORD)
        self.submit(customer, "/Account/Register")
        self.verify(customer)

        page = self.page()
        self.visit(page, "/Account/Login")
        page.get_by_role("link", name="Forgot password?").click()
        expect(page).to_have_url(re.compile(r"/Account/ForgotPassword$"))
        page.locator("#AccountType").select_option("Local")
        page.locator("#Login").fill(phone)
        self.submit(page, "/Account/ForgotPassword")
        expect(page).to_have_url(re.compile(r"/Account/ResetPassword$"))
        code = page.locator("main form strong").inner_text().strip()
        self.assertRegex(code, r"^[0-9]{6}$")
        renewed = "Renewed#2026"
        page.locator("#Code").fill(code)
        page.locator("#Password").fill(renewed)
        page.locator("#ConfirmPassword").fill(renewed + "x")
        self.submit(page, "/Account/ResetPassword")
        expect(page.locator('[data-valmsg-for="ConfirmPassword"]')).to_contain_text("do not match")
        page.locator("#Code").fill(code)
        page.locator("#Password").fill(renewed)
        page.locator("#ConfirmPassword").fill(renewed)
        self.submit(page, "/Account/ResetPassword")
        expect(page).to_have_url(re.compile(r"/Account/Login$"))
        expect(page.get_by_role("alert")).to_contain_text("password has been changed")

        # the old session ends and only the new password works
        customer.goto(BASE + "/Account/Profile")
        expect(customer).to_have_url(re.compile(r"/Account/Login"))
        self.visit(page, "/Account/Login")
        page.locator("#AccountType").select_option("Local")
        page.locator("#UserName").fill(phone)
        page.locator("#Password").fill(TEST_PASSWORD)
        self.submit(page, "/Account/Login")
        expect(page.locator("main")).to_contain_text("Wrong user name or password")
        self.sign_in(page, phone, renewed, "Local")

    def test_delivery_report_and_csv(self):
        admin = self.page()
        self.sign_in(admin, "admin")
        expect(admin.locator('a[href="/Reports/Delivery"]').first).to_be_attached()
        self.visit(admin, "/Reports/Delivery?from=2000-01-01&to=2000-01-02&target=45")
        expect(admin.locator("main h1")).to_contain_text("On-time delivery")
        expect(admin.locator("main")).to_contain_text("No order was delivered or failed")
        hub_rows = admin.locator("main table").first.locator("tbody tr").count()
        with admin.expect_download() as download:
            admin.get_by_role("link", name="Export CSV").click()
        self.assertEqual(download.value.suggested_filename, "R3-2000-01-01-2000-01-02.csv")
        payload = download.value.path().read_bytes()
        self.assertTrue(payload.startswith(b"\xef\xbb\xbf"))
        rows = list(csv.reader(io.StringIO(payload.decode("utf-8-sig"))))
        self.assertEqual(rows[3], ["On-time target (min)", "45"])
        self.assertEqual(rows[5][:3], ["All hubs", "All hubs", "0"])
        self.assertEqual(len([row for row in rows[6:] if row[0] == "Hub"]), hub_rows)
        self.visit(admin, "/Reports/Delivery?from=2000-01-01&to=2000-01-02&target=9")
        expect(admin.locator('[data-valmsg-for="Target"], .field-error').filter(has_text="10 to 180")).to_have_count(1)

    def test_dashboard_filters_date_and_hub(self):
        admin = self.page(360)
        self.sign_in(admin, "admin")
        expect(admin).to_have_url(re.compile(r"/Dashboard$"))
        expect(admin.locator("main h1")).to_have_text("Operations overview")
        admin.locator("#hubId").select_option(label="District 1 Hub")
        admin.locator("#date").fill("2000-01-01")
        admin.locator("main form[method=get] button").click()
        expect(admin.locator("[data-dashboard-orders]")).to_have_text("0")
        expect(admin.locator('section[aria-labelledby^="dashboard-hub-"]')).to_have_count(1)
        admin.get_by_text("Show hourly counts", exact=True).click()
        expect(admin.locator("details[open] time")).to_have_count(24)
        expect(admin.get_by_role("link", name="Revenue (R1)", exact=True).last).to_have_attribute(
            "href", re.compile(r"from=2000-01-01&to=2000-01-01"))

    def test_figma_menu_basket_checkout_and_map(self):
        customer = self.page()
        self.sign_in(customer, "Local Customer")
        self.visit(customer, "/Menu/Hub/1")
        expect(customer.locator(".sb-store-banner")).not_to_contain_text("Current load")
        expect(customer.locator(".sb-store-photos img")).to_have_count(5)
        self.assertTrue(customer.locator(".sb-store-photos img").evaluate_all(
            "images => images.every(img => img.complete && img.naturalWidth > 0)"))
        search = customer.locator('[data-store-search]')
        search.fill("Com Ga Xoi Mo")
        chicken = customer.locator("[data-dish]:visible")
        expect(chicken).to_have_count(1)
        expect(chicken.locator("img")).to_have_attribute("src", re.compile("/comga.jpg$"))
        expect(chicken).to_contain_text("Cơm gà xối mỡ")
        expect(chicken).to_contain_text("Crispy chicken thigh")
        search.fill("bun thit nuong")
        expect(customer.locator("[data-dish]:visible img")).to_have_attribute("src", re.compile("/bunthitnuong.jpg$"))
        search.fill("che ba ba")
        expect(customer.locator("[data-dish]:visible")).to_have_count(0)
        search.fill("Com Tam Suon Nuong")
        expect(customer.locator("[data-dish]:visible")).to_have_count(1)
        dish = customer.locator("[data-dish]:visible")
        item_id = dish.get_attribute("data-id")
        expect(dish.locator("img")).to_have_attribute("src", re.compile("/comtam.jpg$"))
        dish.locator("[data-plus]").click()
        dish.locator("[data-plus]").click()
        expect(customer.locator("[data-basket-count]")).to_contain_text("2")
        expect(customer.locator("[data-basket-lines] img")).to_have_attribute("src", re.compile("/comtam.jpg$"))
        customer.locator("[data-basket-checkout]").click()
        customer.set_viewport_size({"width": 375, "height": 812})
        self.assertEqual(customer.locator('main h2[id^="checkout-"]').evaluate_all(
            "headings => headings.map(heading => heading.id)"),
            ["checkout-dishes", "checkout-address", "checkout-voucher", "checkout-method"])
        expect(customer.locator(".sb-quote-selected img")).to_have_attribute("src", re.compile("/comtam.jpg$"))
        customer.locator(".sb-quote-items summary").click()
        expect(customer.locator(f"#quantity-{item_id}")).to_have_value("2")
        expect(customer.locator("#Latitude")).to_be_hidden()
        customer.locator("[data-delivery-map]").click(position={"x":100, "y":130})
        expect(customer.locator("#Latitude")).to_have_value(re.compile(r"^\d+\.\d+$"))
        expect(customer.locator("#Longitude")).to_have_value(re.compile(r"^\d+\.\d+$"))
        expect(customer.locator("[data-pin-distance]")).to_be_visible()
        self.set_checkout_pin(customer, "11.0")
        expect(customer.locator("[data-pin-outside]")).to_be_visible()
        self.set_checkout_pin(customer)
        expect(customer.locator("[data-pin-distance]")).to_contain_text("3.20 km")
        expect(customer.locator("[data-pin-outside]")).to_be_hidden()
        customer.locator("#Address").fill("Test delivery point in District 1")
        customer.get_by_role("button", name="Calculate total", exact=True).click()
        expect(customer.locator(".sb-checkout-actions")).to_have_css("position", "fixed")
        expect(customer.locator(".sb-checkout-actions").get_by_role("button", name="Place order")).to_be_visible()

    def test_utilization_csv_matches_selected_period(self):
        admin = self.page()
        self.sign_in(admin, "admin")
        self.visit(admin, "/Reports/Utilization?from=2000-01-01&to=2000-01-02")
        screen_rows = admin.locator("main table tbody tr").all()
        with admin.expect_download() as download:
            admin.get_by_role("link", name="Export CSV").click()
        self.assertEqual(download.value.suggested_filename, "R2-2000-01-01-2000-01-02.csv")
        payload = download.value.path().read_bytes()
        self.assertTrue(payload.startswith(b"\xef\xbb\xbf"))
        rows = list(csv.reader(io.StringIO(payload.decode("utf-8-sig"))))
        self.assertEqual([row[1] for row in rows[1:3]], ["2000-01-01", "2000-01-02"])
        self.assertEqual(len(rows[4:]), len(screen_rows))
        for screen, csv_row in zip(screen_rows, rows[4:]):
            self.assertEqual(csv_row[0], screen.locator("th").inner_text().strip())
            self.assertEqual(csv_row[1:3], ["0", "N/A"])
            self.assertEqual(csv_row[3], screen.locator(".sb-report-load span").inner_text().strip())
            self.assertEqual(csv_row[4], "0")

    def test_edit_reports_discontinued_dish(self):
        customer = self.page()
        self.sign_in(customer, "Local Customer")
        self.visit(customer, "/Orders/Edit/4")
        selected = customer.locator('.sb-quote-quantity').evaluate_all(
            "inputs => inputs.filter(input => Number(input.value) > 0).map(input => input.id)")
        self.assertGreaterEqual(len(selected), 2)
        # Choose the line with fewer portions so the edited order stays above minimum subtotal.
        item, kept = sorted(selected, key=lambda key: int(customer.locator("#" + key).input_value()))[:2]
        item_id = item.removeprefix("quantity-")
        item_name = customer.locator(f'label[for="{item}"]').text_content().strip()
        admin = self.page()
        self.sign_in(admin, "admin")
        search_path = "/MenuItems?search=" + quote(item_name)
        self.visit(admin, search_path)
        availability_form = admin.locator('form[action="/MenuItems/SetAvailable"]').filter(
            has=admin.locator(f'input[name="id"][value="{item_id}"]'))
        expect(availability_form.locator('input[name="available"]')).to_have_value("false")
        availability_form.locator("button").click()
        try:
            self.visit(customer, "/Orders/Edit/4")
            expect(customer.locator("[data-unavailable-edit-lines]")).to_contain_text("Saving the edit will remove")
            expect(customer.locator("#" + item)).to_have_count(0)
            customer.locator(".sb-quote-items summary").click()
            quantity = customer.locator("#" + kept)
            quantity.fill(str(int(quantity.input_value()) + 1))
            customer.get_by_role("button", name="Calculate total", exact=True).click()
            expect(customer.locator('[name="ExpectedTotal"]')).to_have_count(1)
            expect(customer.locator("[data-unavailable-edit-lines]")).to_be_visible()
        finally:
            self.visit(admin, search_path)
            expect(availability_form.locator('input[name="available"]')).to_have_value("true")
            availability_form.locator("button").click()

    def test_mobile_navigation_by_role(self):
        for username, route in (
            ("Local Customer", "/Orders"), ("Foreign Tourist", "/Orders"),
            ("Kitchen D1", "/Kitchen"), ("Shipper One", "/Deliveries"),
        ):
            with self.subTest(role=username):
                page = self.page(375)
                self.sign_in(page, username)
                self.visit(page, route)
                header = page.locator("[data-topnav]")
                toggle = header.locator("[data-topnav-toggle]")
                link = header.locator(f'nav a[href="{route}"]')
                self.assertLessEqual(header.bounding_box()["height"], 60)
                expect(link).to_be_hidden()
                toggle.click()
                expect(toggle).to_have_attribute("aria-expanded", "true")
                expect(link).to_be_visible()
                if username in {"Kitchen D1", "Shipper One"}:
                    expect(header.locator('nav a[href="/Menu"]')).to_have_count(0)
                link.focus()
                page.keyboard.press("Escape")
                expect(toggle).to_be_focused()
                expect(toggle).to_have_attribute("aria-expanded", "false")
                expect(link).to_be_hidden()

    def test_admin_hub_pin_and_own_profile(self):
        admin = self.page()
        self.sign_in(admin, "admin")
        self.visit(admin, "/Hubs/Edit/1")
        latitude = admin.locator("#Latitude")
        longitude = admin.locator("#Longitude")
        original = (latitude.input_value(), longitude.input_value())
        admin.locator("[data-pick-hub]").click(position={"x": 100, "y": 100})
        self.assertNotEqual((latitude.input_value(), longitude.input_value()), original)
        self.visit(admin, "/Hubs/Create")
        expect(latitude).to_have_value("")
        expect(longitude).to_have_value("")
        self.visit(admin, "/Users")
        admin.get_by_role("row").filter(has=admin.get_by_role("rowheader", name="admin", exact=True)).get_by_role("link", name="Edit").click()
        admin.locator("#DisplayName").fill("QA Admin")
        admin.get_by_role("button", name="Save", exact=True).click()
        try:
            expect(admin).to_have_url(re.compile(r"/Users$"))
            expect(admin.get_by_role("rowheader", name="QA Admin", exact=True)).to_be_visible()
        finally:
            admin.get_by_role("row").filter(has_text="QA Admin").get_by_role("link", name="Edit").click()
            admin.locator("#DisplayName").fill("admin")
            admin.get_by_role("button", name="Save", exact=True).click()

    def test_only_admin_switches_heavy_rain(self):
        admin = self.page()
        self.sign_in(admin, "admin")
        self.visit(admin, "/Hubs")
        status = admin.locator("section[aria-labelledby='heavy-rain'] strong")
        expect(status).to_have_text("Disabled")
        for username in ("Local Customer", "Foreign Tourist", "Kitchen D1", "Shipper One"):
            other = self.page()
            self.sign_in(other, username)
            token = other.locator('form[action="/Account/Logout"] input[name="__RequestVerificationToken"]').input_value()
            response = other.request.post(BASE + "/Hubs/SetHeavyRain", max_redirects=0,
                                          form={"active": "true", "__RequestVerificationToken": token})
            self.assertEqual(response.status, 302, username)
            self.assertIn("/Account/Denied", response.headers["location"], username)
            self.visit(admin, "/Hubs")
            expect(status).to_have_text("Disabled")
        admin.get_by_role("button", name="Enable surcharge", exact=True).click()
        try:
            expect(status).to_have_text("Enabled")
        finally:
            admin.get_by_role("button", name="Disable surcharge", exact=True).click()
            expect(status).to_have_text("Disabled")

    def test_landing_page_for_visitors(self):
        for width in (360, 768, 1366):
            visitor = self.page(width)
            self.visit(visitor, "/")
            expect(visitor.locator("h1")).to_contain_text("Saigon flavours")
            self.assertEqual(visitor.evaluate("document.documentElement.scrollWidth - document.documentElement.clientWidth"), 0, width)
            self.assertGreaterEqual(visitor.locator(".sb-landing-hubs li").count(), 1)
            visitor.context.add_cookies([{"name": "sb_lang", "value": "vi", "url": BASE}])
            visitor.reload()
            expect(visitor.locator("h1")).to_contain_text("Vị Sài Gòn")
            expect(visitor.get_by_role("link", name="Tạo tài khoản", exact=True)).to_have_attribute("href", "/Account/Register")
            visitor.get_by_role("link", name="Đặt món ngay").click()
            expect(visitor).to_have_url(re.compile(r"/Menu/Hub/\d+$"))
        customer = self.page()
        self.sign_in(customer, "Local Customer")
        customer.goto(BASE + "/")
        expect(customer).to_have_url(re.compile(r"/Menu(?:/Hub/\d+)?$"))
        expect(customer.locator(".sb-landing")).to_have_count(0)

    def catalog_fixture(self, admin):
        self.sign_in(admin, "admin")
        self.visit(admin, "/MenuItems/Create")
        suffix = secrets.token_hex(4)
        name = "Món kiểm thử " + suffix
        name_en = "QA dish " + suffix
        admin.locator("#Name").fill(name)
        admin.locator("#NameEn").fill(name_en)
        admin.locator("#Description").fill("Mô tả tiếng Việt")
        admin.locator("#DescriptionEn").fill("English test description")
        admin.locator("#PhotoPath").select_option("images/menu/goicuon.jpg")
        admin.locator("#BrandId").select_option(label="Banh Mi Corner")
        admin.locator("#CategoryId").select_option(label="Snacks")
        admin.locator("#Price").fill("65000")
        admin.get_by_role("button", name="Save", exact=True).click()
        self.visit(admin, "/MenuItems?search=" + quote(name))
        row = admin.get_by_role("row").filter(has_text=name)
        expect(row).to_have_count(1)
        return name, name_en, row

    def test_catalog_presentation_is_customer_visible(self):
        admin = self.page()
        name, name_en, _ = self.catalog_fixture(admin)
        customer = self.page()
        self.visit(customer, "/Menu/Hub/1")
        dish = customer.locator("[data-dish]").filter(has_text=name_en)
        expect(dish).to_contain_text("English test description")
        expect(dish.locator("img")).to_have_attribute("src", re.compile("/goicuon.jpg$"))
        customer.locator('form.sb-lang button[value="vi"]').click()
        expect(customer.locator("[data-dish]").filter(has_text=name)).to_contain_text("Mô tả tiếng Việt")

    def test_catalog_rename_keeps_presentation_fields(self):
        admin = self.page()
        name, name_en, row = self.catalog_fixture(admin)
        row.get_by_role("link", name="Edit", exact=True).click()
        admin.locator("#Name").fill(name + " đã đổi")
        admin.locator("#NameEn").fill(name_en + " renamed")
        admin.get_by_role("button", name="Save", exact=True).click()
        customer = self.page()
        self.visit(customer, "/Menu/Hub/1")
        dish = customer.locator("[data-dish]").filter(has_text=name_en + " renamed")
        expect(dish).to_contain_text("English test description")
        expect(dish.locator("img")).to_have_attribute("src", re.compile("/goicuon.jpg$"))

    def test_order_and_kitchen_keep_catalog_name_at_sale(self):
        admin = self.page()
        _, name_en, row = self.catalog_fixture(admin)
        customer = self.page()
        self.sign_in(customer, "Local Customer")
        self.visit(customer, "/Menu/Hub/1")
        dish = customer.locator("[data-dish]").filter(has_text=name_en)
        dish.locator("[data-plus]").click()
        customer.locator("[data-basket-checkout]").click()
        customer.locator("#Address").fill("Test delivery point")
        self.set_checkout_pin(customer)
        customer.get_by_role("button", name="Calculate total", exact=True).click()
        customer.locator('input[name="PaymentMethod"][value="Cod"]').check()
        customer.get_by_role("button", name="Place order", exact=True).click()
        expect(customer).to_have_url(re.compile(r"/Orders/Detail/\d+$"))
        order_path = urlparse(customer.url).path
        row.get_by_role("link", name="Edit", exact=True).click()
        admin.locator("#NameEn").fill(name_en + " renamed")
        admin.get_by_role("button", name="Save", exact=True).click()
        self.visit(customer, order_path)
        order_summary = customer.locator("section[aria-labelledby='order-price']")
        expect(order_summary).to_contain_text(name_en)
        expect(order_summary).not_to_contain_text(name_en + " renamed")
        kitchen = self.page()
        self.sign_in(kitchen, "Kitchen D1")
        expect(kitchen.get_by_text("1 × " + name_en, exact=True)).to_be_visible()
        self.visit(admin, "/Reports/Revenue")
        expect(admin.locator("section[aria-labelledby='h-cat']")).to_contain_text("Snacks")

    def test_kitchen_refresh_preserves_rejection_draft(self):
        kitchen = self.page()
        kitchen.clock.install()
        self.sign_in(kitchen, "Kitchen D1")
        board = kitchen.locator("[data-live-queue]")
        expect(board.locator('[data-wait-since]').first).to_have_text(re.compile(r"^\d+$"))
        expect(board.locator("time").first).to_have_text(re.compile(r"^\d{2}:\d{2}$"))
        rejection = board.locator("details").first
        rejection.locator("summary").click()
        draft = rejection.locator("textarea")
        draft.fill("Keep this draft")
        kitchen.clock.fast_forward(31_000)
        expect(draft).to_have_value("Keep this draft")
        draft.clear()
        rejection.locator("summary").click()
        kitchen.locator("main h1").click()
        with kitchen.expect_navigation(wait_until="domcontentloaded"):
            kitchen.clock.fast_forward(31_000)
        expect(board).to_be_visible()


class BrowserTestResult(unittest.TextTestResult):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, **kwargs)
        self.results = []

    def record(self, test, outcome):
        name = test.id().rsplit(".", 1)[-1]
        if name in TEST_IDS:
            self.results.append({"id": TEST_IDS[name], "name": name, "outcome": outcome})

    def addSuccess(self, test):
        super().addSuccess(test)
        self.record(test, "Passed")

    def addFailure(self, test, err):
        super().addFailure(test, err)
        self.record(test, "Failed")

    def addError(self, test, err):
        super().addError(test, err)
        self.record(test, "Failed")


if __name__ == "__main__":
    runner = unittest.TextTestRunner(stream=sys.stdout, verbosity=2, resultclass=BrowserTestResult)
    result = unittest.main(testRunner=runner, exit=False).result
    if output := os.environ.get("SAIGONBITE_BROWSER_RESULTS"):
        if len(result.results) != len(TEST_IDS):
            raise RuntimeError("Run every browser test to write the consolidated results.")
        path = Path(output)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps({"date": datetime.now().date().isoformat(), "results": result.results}, indent=2),
                        encoding="utf-8")
    raise SystemExit(not result.wasSuccessful())
