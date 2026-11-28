using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace Vintagestory.GameContent;

public class GuiDialogTrader : GuiDialog
{
	private InventoryTrader traderInventory;

	private EntityAgent owningEntity;

	private double prevPlrAbsFixedX;

	private double prevPlrAbsFixedY;

	private double prevTdrAbsFixedX;

	private double prevTdrAbsFixedY;

	private double notifyPlayerMoneyTextSeconds;

	private double notifyTraderMoneyTextSeconds;

	private int rows = 4;

	private int cols = 4;

	private int curTab;

	private string currentSearchText = string.Empty;

	private int currentPriceMin;

	private int currentPriceMax = 10000;

	private ModSystemAuction auctionSys;

	private InventoryGeneric auctionSlotInv;

	private GuiElementCellList<Auction> listElem;

	private List<Auction> auctions;

	private ElementBounds clipBounds;

	private AuctionCellEntry selectedElem;

	public override string ToggleKeyCombinationCode => null;

	private bool auctionHouseEnabled => capi.World.Config.GetBool("auctionHouse", defaultValue: true);

	public override bool PrefersUngrabbedMouse => false;

	public override float ZSize => 300f;

	public GuiDialogTrader(InventoryTrader traderInventory, EntityAgent owningEntity, ICoreClientAPI capi, int rows = 4, int cols = 4)
		: base(capi)
	{
		auctionSys = capi.ModLoader.GetModSystem<ModSystemAuction>();
		auctionSys.OnCellUpdateClient = () =>
		{
			listElem?.ReloadCells(auctions);
			ApplySearchFilters();
			updateScrollbarBounds();
		};
		auctionSys.curTraderClient = owningEntity as EntityTradingHumanoid;
		this.traderInventory = traderInventory;
		this.owningEntity = owningEntity;
		this.rows = rows;
		this.cols = cols;
		if (!auctionSys.createAuctionSlotByPlayer.TryGetValue(capi.World.Player.PlayerUID, out auctionSlotInv))
		{
			auctionSys.createAuctionSlotByPlayer[capi.World.Player.PlayerUID] = (auctionSlotInv = new InventoryGeneric(1, "auctionslot-" + capi.World.Player.PlayerUID, capi, (int idx, InventoryGeneric inv) => new ItemSlotAuction(inv)));
			auctionSlotInv.OnGetSuitability = (ItemSlot s, ItemSlot t, bool isMerge) => -1f;
		}
		capi.Network.SendPacketClient(capi.World.Player.InventoryManager.OpenInventory(auctionSlotInv));
		Compose();
	}

	public void Compose()
	{
		GuiTab[] tabs = new GuiTab[3]
		{
			new GuiTab
			{
				Name = Lang.Get("Local goods"),
				DataInt = 0
			},
			new GuiTab
			{
				Name = Lang.Get("Auction house"),
				DataInt = 1
			},
			new GuiTab
			{
				Name = Lang.Get("Your Auctions"),
				DataInt = 2
			}
		};
		ElementBounds bounds = ElementBounds.Fixed(0.0, -24.0, 400.0, 25.0);
		CairoFont cairoFont = CairoFont.WhiteDetailText();
		if (!auctionHouseEnabled)
		{
			tabs = new GuiTab[1]
			{
				new GuiTab
				{
					Name = Lang.Get("Local goods"),
					DataInt = 0
				}
			};
		}
		ElementBounds elementBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
		elementBounds.BothSizing = ElementSizing.FitToChildren;
		ElementBounds bounds2 = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(0.0 - GuiStyle.DialogToScreenPadding, 0.0);
		ElementBounds elementBounds2 = ElementBounds.Fixed(EnumDialogArea.LeftFixed, 0.0, 0.0, 0.0, 0.0).WithFixedPadding(8.0, 5.0);
		ElementBounds elementBounds3 = ElementBounds.Fixed(EnumDialogArea.RightFixed, 0.0, 0.0, 0.0, 0.0).WithFixedPadding(8.0, 5.0);
		string displayName = owningEntity.GetBehavior<EntityBehaviorNameTag>().DisplayName;
		string text = Lang.GetMatching("tradingwindow-" + owningEntity.Code.Path, displayName);
		if (curTab > 0)
		{
			text = Lang.Get("tradertabtitle-" + curTab);
		}
		SingleComposer = capi.Gui.CreateCompo("traderdialog-" + owningEntity.EntityId, bounds2).AddShadedDialogBG(elementBounds).AddDialogTitleBar(text, OnTitleBarClose)
			.AddHorizontalTabs(tabs, bounds, OnTabClicked, cairoFont, cairoFont.Clone().WithColor(GuiStyle.ActiveButtonTextColor), "tabs")
			.BeginChildElements(elementBounds);
		SingleComposer.GetHorizontalTabs("tabs").activeElement = curTab;
		if (curTab == 0)
		{
			double unscaledSlotPadding = GuiElementItemSlotGridBase.unscaledSlotPadding;
			ElementBounds elementBounds4 = ElementStdBounds.SlotGrid(EnumDialogArea.None, unscaledSlotPadding, 70.0 + unscaledSlotPadding, cols, rows).FixedGrow(2.0 * unscaledSlotPadding, 2.0 * unscaledSlotPadding);
			ElementBounds elementBounds5 = ElementStdBounds.SlotGrid(EnumDialogArea.None, unscaledSlotPadding + elementBounds4.fixedWidth + 20.0, 70.0 + unscaledSlotPadding, cols, rows).FixedGrow(2.0 * unscaledSlotPadding, 2.0 * unscaledSlotPadding);
			ElementBounds bounds3 = ElementStdBounds.SlotGrid(EnumDialogArea.None, unscaledSlotPadding + elementBounds4.fixedWidth + 20.0, 15.0 + unscaledSlotPadding, cols, 1).FixedGrow(2.0 * unscaledSlotPadding, 2.0 * unscaledSlotPadding).FixedUnder(elementBounds5, 5.0);
			ElementBounds elementBounds6 = ElementStdBounds.SlotGrid(EnumDialogArea.None, unscaledSlotPadding, 15.0 + unscaledSlotPadding, cols, 1).FixedGrow(2.0 * unscaledSlotPadding, 2.0 * unscaledSlotPadding).FixedUnder(elementBounds4, 5.0);
			ElementBounds elementBounds7 = ElementBounds.Fixed(unscaledSlotPadding, 85.0 + 2.0 * unscaledSlotPadding + elementBounds4.fixedHeight + elementBounds6.fixedHeight, 200.0, 25.0);
			ElementBounds elementBounds8 = ElementBounds.Fixed(elementBounds4.fixedWidth + unscaledSlotPadding + 20.0, 85.0 + 2.0 * unscaledSlotPadding + elementBounds4.fixedHeight + elementBounds6.fixedHeight, 200.0, 25.0);
			ElementBounds elementBounds9 = elementBounds8.FlatCopy().WithFixedOffset(0.0, elementBounds8.fixedHeight);
			ElementBounds elementBounds10 = elementBounds7.FlatCopy().WithFixedOffset(0.0, elementBounds7.fixedHeight);
			CairoFont cairoFont2 = CairoFont.WhiteDetailText();
			cairoFont2.Color[3] *= 0.7;
			SingleComposer.AddStaticText(Lang.Get("trader-newgoodsdelivery", (owningEntity as EntityTradingHumanoid).NextRefreshTotalDays()), cairoFont2, ElementBounds.Fixed(unscaledSlotPadding, 20.0 + unscaledSlotPadding, 430.0, 25.0)).AddStaticText(Lang.Get("You can Buy"), CairoFont.WhiteDetailText(), ElementBounds.Fixed(unscaledSlotPadding, 50.0 + unscaledSlotPadding, 200.0, 25.0)).AddStaticText(Lang.Get("You can Sell"), CairoFont.WhiteDetailText(), ElementBounds.Fixed(elementBounds4.fixedWidth + unscaledSlotPadding + 20.0, 50.0 + unscaledSlotPadding, 200.0, 25.0))
				.AddItemSlotGrid(traderInventory, DoSendPacket, cols, new int[rows * cols].Fill((int i) => i), elementBounds4, "traderSellingSlots")
				.AddItemSlotGrid(traderInventory, DoSendPacket, cols, new int[cols].Fill((int i) => rows * cols + i), elementBounds6, "playerBuyingSlots")
				.AddItemSlotGrid(traderInventory, DoSendPacket, cols, new int[rows * cols].Fill((int i) => rows * cols + cols + i), elementBounds5, "traderBuyingSlots")
				.AddItemSlotGrid(traderInventory, DoSendPacket, cols, new int[cols].Fill((int i) => rows * cols + cols + rows * cols + i), bounds3, "playerSellingSlots")
				.AddStaticText(Lang.Get("trader-yourselection"), CairoFont.WhiteDetailText(), ElementBounds.Fixed(unscaledSlotPadding, 70.0 + 2.0 * unscaledSlotPadding + elementBounds4.fixedHeight, 150.0, 25.0))
				.AddStaticText(Lang.Get("trader-youroffer"), CairoFont.WhiteDetailText(), ElementBounds.Fixed(elementBounds4.fixedWidth + unscaledSlotPadding + 20.0, 70.0 + 2.0 * unscaledSlotPadding + elementBounds4.fixedHeight, 150.0, 25.0))
				.AddDynamicText("", CairoFont.WhiteDetailText(), elementBounds7, "costText")
				.AddDynamicText("", CairoFont.WhiteDetailText(), elementBounds10, "playerMoneyText")
				.AddDynamicText("", CairoFont.WhiteDetailText(), elementBounds8, "gainText")
				.AddDynamicText("", CairoFont.WhiteDetailText(), elementBounds9, "traderMoneyText")
				.AddSmallButton(Lang.Get("Goodbye!"), OnByeClicked, elementBounds2.FixedUnder(elementBounds10, 20.0))
				.AddSmallButton(Lang.Get("Buy / Sell"), OnBuySellClicked, elementBounds3.FixedUnder(elementBounds9, 20.0), EnumButtonStyle.Normal, "buysellButton")
				.EndChildElements()
				.Compose();
			SingleComposer.GetButton("buysellButton").Enabled = false;
			CalcAndUpdateAssetsDisplay();
			return;
		}
		ElementBounds elementBounds11 = ElementBounds.Fixed(0.0, 25.0, 770.0, 377.0);
		List<Auction> list = ((curTab != 2) ? auctionSys.activeAuctions : auctionSys.ownAuctions);
		auctions = list;
		bool flag = auctions.Count > capi.Settings.Int["auctionSearchbarThreshold"];
		ElementBounds elementBounds12 = ElementBounds.Fixed(0.0, 25.0, 280.0, 30.0);
		double num = CairoFont.WhiteSmallText().GetTextExtents(Lang.Get("auction-search-pricemin")).Width / (double)RuntimeEnv.GUIScale;
		double num2 = CairoFont.WhiteSmallText().GetTextExtents(Lang.Get("auction-search-pricemax")).Width / (double)RuntimeEnv.GUIScale;
		ElementBounds elementBounds13 = ElementBounds.Fixed(0.0, 25.0, 16.0 + num, 30.0).RightOf(elementBounds12).WithFixedOffset(10.0, 3.0);
		ElementBounds elementBounds14 = ElementBounds.Fixed(0.0, 25.0, 80.0, 30.0).RightOf(elementBounds13);
		ElementBounds elementBounds15 = ElementBounds.Fixed(0.0, 30.0, 20.0, 30.0).RightOf(elementBounds14).WithFixedOffset(3.0, 0.0);
		ElementBounds elementBounds16 = ElementBounds.Fixed(0.0, 25.0, 16.0 + num2, 30.0).RightOf(elementBounds15).WithFixedOffset(25.0, 3.0);
		ElementBounds elementBounds17 = ElementBounds.Fixed(0.0, 25.0, 80.0, 30.0).RightOf(elementBounds16).WithFixedOffset(0.0, 0.0);
		ElementBounds elementBounds18 = ElementBounds.Fixed(0.0, 30.0, 20.0, 30.0).RightOf(elementBounds17).WithFixedOffset(3.0, 0.0);
		ElementBounds elementBounds19 = ElementBounds.Fixed(0.0, 25.0, 30.0, 30.0).RightOf(elementBounds18).WithFixedOffset(25.0, -2.0);
		if (flag && (curTab == 1 || curTab == 2))
		{
			elementBounds11 = elementBounds11.FixedUnder(elementBounds12).WithFixedOffset(0.0, -10.0);
			double val = elementBounds12.fixedWidth + elementBounds13.fixedWidth + elementBounds14.fixedWidth + elementBounds16.fixedWidth + elementBounds17.fixedWidth + elementBounds18.fixedWidth + elementBounds19.fixedWidth;
			elementBounds11.fixedWidth = Math.Max(elementBounds11.fixedWidth, val);
		}
		clipBounds = elementBounds11.ForkBoundingParent();
		ElementBounds elementBounds20 = elementBounds11.FlatCopy();
		ElementBounds bounds4 = elementBounds20.CopyOffsetedSibling(3.0 + elementBounds11.fixedWidth + 7.0).WithFixedWidth(20.0);
		ItemStack singleCurrencyStack = capi.ModLoader.GetModSystem<ModSystemAuction>().SingleCurrencyStack;
		double unscaledFontsize = CairoFont.WhiteDetailText().UnscaledFontsize;
		RichTextComponentBase[] components = new RichTextComponentBase[1]
		{
			new ItemstackTextComponent(capi, singleCurrencyStack, unscaledFontsize * 3.0, 0.0, EnumFloat.Inline)
			{
				VerticalAlign = EnumVerticalAlign.Top,
				offX = 0.0 - GuiElement.scaled(unscaledFontsize * 0.5),
				offY = 0.0 - GuiElement.scaled(unscaledFontsize * 0.75)
			}
		};
		if (curTab == 1)
		{
			SingleComposer.AddIf(flag).AddTextInput(elementBounds12, OnSearchTextChanged, CairoFont.WhiteSmallishText(), "searchField").AddStaticText(Lang.Get("auction-search-pricemin"), CairoFont.WhiteSmallText(), elementBounds13)
				.AddNumberInput(elementBounds14, OnPriceMinChange, CairoFont.WhiteSmallishText(), "priceMin")
				.AddRichtext(components, elementBounds15)
				.AddRichtext(Lang.Get("auction-search-pricemax"), CairoFont.WhiteSmallText(), elementBounds16)
				.AddNumberInput(elementBounds17, OnPriceMaxChange, CairoFont.WhiteSmallishText(), "priceMax")
				.AddRichtext(components, elementBounds18)
				.AddButton("X", OnClear, elementBounds19, EnumButtonStyle.Normal, "clearBtn")
				.AddHoverText(Lang.Get("auction-search-reset"), CairoFont.WhiteSmallText(), 150, elementBounds19, "clearBtnHover")
				.EndIf()
				.BeginClip(clipBounds)
				.AddInset(elementBounds20, 3)
				.AddCellList(elementBounds11, createCell, auctions, "stacklist")
				.EndClip()
				.AddVerticalScrollbar(OnNewScrollbarValue, bounds4, "scrollbar")
				.AddSmallButton(Lang.Get("Goodbye!"), OnByeClicked, elementBounds2.FixedUnder(clipBounds, 20.0))
				.AddSmallButton(Lang.Get("Buy"), OnBuyAuctionClicked, elementBounds3.FixedUnder(clipBounds, 20.0), EnumButtonStyle.Normal, "buyauction");
		}
		if (curTab == 2)
		{
			ElementBounds elementBounds21 = ElementBounds.Fixed(EnumDialogArea.RightFixed, 0.0, 0.0, 0.0, 0.0).WithFixedPadding(8.0, 5.0);
			string text2 = Lang.Get("Place Auction");
			string text3 = Lang.Get("Cancel Auction");
			double num3 = CairoFont.ButtonText().GetTextExtents(text2).Width / (double)RuntimeEnv.GUIScale;
			SingleComposer.AddIf(flag).AddTextInput(elementBounds12, OnSearchTextChanged, CairoFont.WhiteSmallishText(), "searchField").AddStaticText(Lang.Get("auction-search-pricemin"), CairoFont.WhiteSmallText(), elementBounds13)
				.AddNumberInput(elementBounds14, OnPriceMinChange, CairoFont.WhiteSmallishText(), "priceMin")
				.AddRichtext(components, elementBounds15)
				.AddRichtext(Lang.Get("auction-search-pricemax"), CairoFont.WhiteSmallText(), elementBounds16)
				.AddNumberInput(elementBounds17, OnPriceMaxChange, CairoFont.WhiteSmallishText(), "priceMax")
				.AddRichtext(components, elementBounds18)
				.AddButton("X", OnClear, elementBounds19, EnumButtonStyle.Normal, "clearBtn")
				.AddHoverText(Lang.Get("auction-search-reset"), CairoFont.WhiteSmallText(), 150, elementBounds19, "clearBtnHover")
				.EndIf()
				.BeginClip(clipBounds)
				.AddInset(elementBounds20, 3)
				.AddCellList(elementBounds11, createCell, auctionSys.ownAuctions, "stacklist")
				.EndClip()
				.AddVerticalScrollbar(OnNewScrollbarValue, bounds4, "scrollbar")
				.AddSmallButton(Lang.Get("Goodbye!"), OnByeClicked, elementBounds2.FixedUnder(clipBounds, 20.0))
				.AddSmallButton(Lang.Get("Place Auction"), OnCreateAuction, elementBounds3.FixedUnder(clipBounds, 20.0), EnumButtonStyle.Normal, "placeAuction")
				.AddSmallButton(text3, OnCancelAuction, elementBounds21.FlatCopy().FixedUnder(clipBounds, 20.0).WithFixedAlignmentOffset(0.0 - num3, 0.0), EnumButtonStyle.Normal, "cancelAuction")
				.AddSmallButton(Lang.Get("Collect Funds"), OnCollectFunds, elementBounds21.FlatCopy().FixedUnder(clipBounds, 20.0).WithFixedAlignmentOffset(0.0 - num3, 0.0), EnumButtonStyle.Normal, "collectFunds")
				.AddSmallButton(Lang.Get("Retrieve Items"), OnRetrieveItems, elementBounds21.FixedUnder(clipBounds, 20.0).WithFixedAlignmentOffset(0.0 - num3, 0.0), EnumButtonStyle.Normal, "retrieveItems");
		}
		if (curTab == 1 || curTab == 2)
		{
			selectedElem = null;
			listElem = SingleComposer.GetCellList<Auction>("stacklist");
			listElem.BeforeCalcBounds();
			listElem.UnscaledCellVerPadding = 0;
			listElem.unscaledCellSpacing = 5;
			SingleComposer.EndChildElements().Compose();
			updateScrollbarBounds();
			if (flag)
			{
				GuiElementTextInput textInput = SingleComposer.GetTextInput("searchField");
				textInput.SetPlaceHolderText(Lang.Get("auction-search-placeholder"));
				textInput.SetValue(currentSearchText);
				GuiElementNumberInput numberInput = SingleComposer.GetNumberInput("priceMin");
				numberInput.IntMode = true;
				numberInput.SetValue(currentPriceMin);
				GuiElementNumberInput numberInput2 = SingleComposer.GetNumberInput("priceMax");
				numberInput2.IntMode = true;
				numberInput2.SetValue(currentPriceMax);
				UpdateClearButton();
				ApplySearchFilters();
			}
			didClickAuctionElem(-1);
		}
	}

	private bool OnClear()
	{
		ResetSearch();
		SingleComposer.GetTextInput("searchField")?.SetValue(currentSearchText);
		SingleComposer.GetNumberInput("priceMin")?.SetValue(currentPriceMin);
		SingleComposer.GetNumberInput("priceMax")?.SetValue(currentPriceMax);
		ApplySearchFilters();
		return true;
	}

	private void ResetSearch()
	{
		currentSearchText = string.Empty;
		currentPriceMin = 0;
		currentPriceMax = 10000;
	}

	private void OnPriceMinChange(string text)
	{
		currentPriceMin = Math.Max(text.ToInt(), 0);
		ApplySearchFilters();
	}

	private void OnPriceMaxChange(string text)
	{
		currentPriceMax = Math.Min(text.ToInt(), 10000);
		ApplySearchFilters();
	}

	private void OnSearchTextChanged(string text)
	{
		if (!(currentSearchText == text))
		{
			currentSearchText = text;
			ApplySearchFilters();
		}
	}

	private void ApplySearchFilters()
	{
		if (curTab != 1 && curTab != 2)
		{
			return;
		}
		UpdateClearButton();
		GuiElementCellList<Auction> cellList = SingleComposer.GetCellList<Auction>("stacklist");
		if (cellList == null)
		{
			return;
		}
		Regex regex = GuiDialog.RegexFromSearchText(currentSearchText);
		Regex regex2 = GuiDialog.RegexFromSearchText(currentSearchText, strict: true);
		new List<WeightedAuction>();
		foreach (IGuiElementCell elementCell in cellList.elementCells)
		{
			AuctionCellEntry auctionCellEntry = elementCell as AuctionCellEntry;
			Auction auction = auctionCellEntry.auction;
			auctionCellEntry.weightedAuction = null;
			auctionCellEntry.skipHeightCalcOnce = true;
			if (auction.Price < currentPriceMin || auction.Price > currentPriceMax)
			{
				auctionCellEntry.Visible = false;
				continue;
			}
			string name = auction.ItemStack.GetName();
			int num = GuiDialog.CountMatches(name, regex);
			int strictNameMatches = GuiDialog.CountMatches(name, regex2);
			int num2 = GuiDialog.CountMatches(auction.SellerName, regex);
			int strictSellerMatches = GuiDialog.CountMatches(auction.SellerName, regex2);
			auctionCellEntry.Visible = num > 0 || num2 > 0;
			if (auctionCellEntry.Visible)
			{
				(elementCell as AuctionCellEntry).weightedAuction = new WeightedAuction
				{
					NameLength = name.Length,
					NameMatches = num,
					StrictNameMatches = strictNameMatches,
					SellerMatches = num2,
					StrictSellerMatches = strictSellerMatches
				};
			}
		}
		if (currentSearchText.Length > 0)
		{
			cellList.elementCells.Sort((IGuiElementCell a, IGuiElementCell b) =>
			{
				WeightedAuction weightedAuction = (a as AuctionCellEntry).weightedAuction;
				WeightedAuction weightedAuction2 = (b as AuctionCellEntry).weightedAuction;
				if (weightedAuction == null && weightedAuction2 == null)
				{
					return 0;
				}
				if (weightedAuction == null)
				{
					return 1;
				}
				if (weightedAuction2 == null)
				{
					return -1;
				}
				int num3 = weightedAuction2.StrictNameMatches - weightedAuction.StrictNameMatches;
				if (num3 != 0)
				{
					return num3;
				}
				int num4 = weightedAuction2.NameMatches - weightedAuction.NameMatches;
				if (num4 != 0)
				{
					return num4;
				}
				int num5 = weightedAuction2.StrictSellerMatches - weightedAuction.StrictSellerMatches;
				if (num5 != 0)
				{
					return num5;
				}
				int num6 = weightedAuction2.SellerMatches - weightedAuction.SellerMatches;
				if (num6 != 0)
				{
					return num6;
				}
				int num7 = weightedAuction.NameLength - weightedAuction2.NameLength;
				return (num7 != 0) ? num7 : 0;
			});
		}
		cellList.FilterCells((IGuiElementCell cell) => (cell as AuctionCellEntry).Visible);
		updateScrollbarBounds();
	}

	private void UpdateClearButton()
	{
		GuiElementHoverText hoverText = SingleComposer.GetHoverText("clearBtnHover");
		if (hoverText != null)
		{
			bool flag = !string.IsNullOrWhiteSpace(currentSearchText) || (int)SingleComposer.GetNumberInput("priceMin").GetValue() != 0 || (int)SingleComposer.GetNumberInput("priceMax").GetValue() != 10000;
			SingleComposer.GetButton("clearBtn").Visible = flag;
			hoverText.SetAutoDisplay(flag);
		}
	}

	private void updateScrollbarBounds()
	{
		if (listElem != null)
		{
			GuiElementScrollbar scrollbar = SingleComposer.GetScrollbar("scrollbar");
			scrollbar?.Bounds.CalcWorldBounds();
			scrollbar?.SetHeights((float)clipBounds.fixedHeight, (float)listElem.Bounds.fixedHeight);
		}
	}

	private void OnNewScrollbarValue(float value)
	{
		listElem = SingleComposer.GetCellList<Auction>("stacklist");
		listElem.Bounds.fixedY = 0f - value;
		listElem.Bounds.CalcWorldBounds();
	}

	private bool OnCancelAuction()
	{
		if (selectedElem?.auction == null)
		{
			return false;
		}
		auctionSys.RetrieveAuctionClient(owningEntity, selectedElem.auction.AuctionId);
		return true;
	}

	private bool OnBuyAuctionClicked()
	{
		if (selectedElem?.auction == null)
		{
			return false;
		}
		object obj = capi.OpenedGuis.FirstOrDefault((object d) => d is GuiDialogConfirmPurchase);
		if (obj != null)
		{
			(obj as GuiDialog).Focus();
			return true;
		}
		new GuiDialogConfirmPurchase(capi, capi.World.Player.Entity, owningEntity, selectedElem.auction).TryOpen();
		return true;
	}

	private bool OnCollectFunds()
	{
		if (selectedElem?.auction == null)
		{
			return false;
		}
		auctionSys.RetrieveAuctionClient(owningEntity, selectedElem.auction.AuctionId);
		return true;
	}

	private bool OnRetrieveItems()
	{
		if (selectedElem?.auction == null)
		{
			return false;
		}
		auctionSys.RetrieveAuctionClient(owningEntity, selectedElem.auction.AuctionId);
		return true;
	}

	private IGuiElementCell createCell(Auction auction, ElementBounds bounds)
	{
		bounds.fixedPaddingY = 0.0;
		return new AuctionCellEntry(capi, auctionSlotInv, bounds, auction, didClickAuctionElem);
	}

	private void didClickAuctionElem(int index)
	{
		if (selectedElem != null)
		{
			selectedElem.Selected = false;
		}
		if (index >= 0)
		{
			selectedElem = SingleComposer.GetCellList<Auction>("stacklist").elementCells[index] as AuctionCellEntry;
			selectedElem.Selected = true;
		}
		if (curTab == 2)
		{
			Auction auction = selectedElem?.auction;
			bool flag = (auction != null && auction.State == EnumAuctionState.Sold) || (auction != null && auction.State == EnumAuctionState.SoldRetrieved);
			SingleComposer.GetButton("cancelAuction").Visible = auction != null && auction.State == EnumAuctionState.Active;
			SingleComposer.GetButton("retrieveItems").Visible = (auction != null && auction.State == EnumAuctionState.Expired) || (flag && auction.SellerUid != capi.World.Player.PlayerUID);
			SingleComposer.GetButton("collectFunds").Visible = flag && auction.SellerUid == capi.World.Player.PlayerUID;
		}
	}

	private bool OnCreateAuction()
	{
		object obj = capi.OpenedGuis.FirstOrDefault((object d) => d is GuiDialogCreateAuction);
		if (obj != null)
		{
			(obj as GuiDialog).Focus();
			return true;
		}
		new GuiDialogCreateAuction(capi, owningEntity, auctionSlotInv).TryOpen();
		return true;
	}

	private void OnTabClicked(int tab)
	{
		curTab = tab;
		Compose();
	}

	private void CalcAndUpdateAssetsDisplay()
	{
		int playerAssets = InventoryTrader.GetPlayerAssets(capi.World.Player.Entity);
		SingleComposer.GetDynamicText("playerMoneyText")?.SetNewText(Lang.Get("You have {0} Gears", playerAssets));
		int traderAssets = traderInventory.GetTraderAssets();
		SingleComposer.GetDynamicText("traderMoneyText")?.SetNewText(Lang.Get("{0} has {1} Gears", owningEntity.GetBehavior<EntityBehaviorNameTag>().DisplayName, traderAssets));
	}

	private void TraderInventory_SlotModified(int slotid)
	{
		int totalCost = traderInventory.GetTotalCost();
		int totalGain = traderInventory.GetTotalGain();
		SingleComposer.GetDynamicText("costText")?.SetNewText((totalCost > 0) ? Lang.Get("Total Cost: {0} Gears", totalCost) : "");
		SingleComposer.GetDynamicText("gainText")?.SetNewText((totalGain > 0) ? Lang.Get("Total Gain: {0} Gears", totalGain) : "");
		if (SingleComposer.GetButton("buysellButton") != null)
		{
			SingleComposer.GetButton("buysellButton").Enabled = totalCost > 0 || totalGain > 0;
			CalcAndUpdateAssetsDisplay();
		}
	}

	private bool OnBuySellClicked()
	{
		EnumTransactionResult enumTransactionResult = traderInventory.TryBuySell(capi.World.Player);
		if (enumTransactionResult == EnumTransactionResult.Success)
		{
			capi.Gui.PlaySound(new AssetLocation("sounds/effect/cashregister"), randomizePitch: false, 0.25f);
			(owningEntity as EntityTradingHumanoid).TalkUtil?.Talk(EnumTalkType.Purchase);
		}
		if (enumTransactionResult == EnumTransactionResult.PlayerNotEnoughAssets)
		{
			(owningEntity as EntityTradingHumanoid).TalkUtil?.Talk(EnumTalkType.Complain);
			if (notifyPlayerMoneyTextSeconds <= 0.0)
			{
				prevPlrAbsFixedX = SingleComposer.GetDynamicText("playerMoneyText").Bounds.absFixedX;
				prevPlrAbsFixedY = SingleComposer.GetDynamicText("playerMoneyText").Bounds.absFixedY;
			}
			notifyPlayerMoneyTextSeconds = 1.5;
		}
		if (enumTransactionResult == EnumTransactionResult.TraderNotEnoughAssets)
		{
			(owningEntity as EntityTradingHumanoid).TalkUtil?.Talk(EnumTalkType.Complain);
			if (notifyTraderMoneyTextSeconds <= 0.0)
			{
				prevTdrAbsFixedX = SingleComposer.GetDynamicText("traderMoneyText").Bounds.absFixedX;
				prevTdrAbsFixedY = SingleComposer.GetDynamicText("traderMoneyText").Bounds.absFixedY;
			}
			notifyTraderMoneyTextSeconds = 1.5;
		}
		if (enumTransactionResult == EnumTransactionResult.TraderNotEnoughSupplyOrDemand)
		{
			(owningEntity as EntityTradingHumanoid).TalkUtil?.Talk(EnumTalkType.Complain);
		}
		capi.Network.SendEntityPacket(owningEntity.EntityId, 1000);
		TraderInventory_SlotModified(0);
		CalcAndUpdateAssetsDisplay();
		return true;
	}

	private bool OnByeClicked()
	{
		TryClose();
		return true;
	}

	private void DoSendPacket(object p)
	{
		capi.Network.SendEntityPacket(owningEntity.EntityId, p);
	}

	private void OnTitleBarClose()
	{
		TryClose();
	}

	public override void OnGuiOpened()
	{
		base.OnGuiOpened();
		traderInventory.SlotModified += TraderInventory_SlotModified;
		auctionSys.DidEnterAuctionHouse(owningEntity);
	}

	public override void OnGuiClosed()
	{
		base.OnGuiClosed();
		traderInventory.SlotModified -= TraderInventory_SlotModified;
		(owningEntity as EntityTradingHumanoid).TalkUtil?.Talk(EnumTalkType.Goodbye);
		capi.World.Player.InventoryManager.CloseInventoryAndSync(traderInventory);
		SingleComposer.GetSlotGrid("traderSellingSlots")?.OnGuiClosed(capi);
		SingleComposer.GetSlotGrid("playerBuyingSlots")?.OnGuiClosed(capi);
		SingleComposer.GetSlotGrid("traderBuyingSlots")?.OnGuiClosed(capi);
		SingleComposer.GetSlotGrid("playerSellingSlots")?.OnGuiClosed(capi);
		auctionSlotInv[0].Itemstack = null;
		capi.World.Player.InventoryManager.CloseInventoryAndSync(auctionSlotInv);
		auctionSys.DidLeaveAuctionHouse(owningEntity);
	}

	public override void OnBeforeRenderFrame3D(float deltaTime)
	{
		base.OnBeforeRenderFrame3D(deltaTime);
		if (notifyPlayerMoneyTextSeconds > 0.0)
		{
			notifyPlayerMoneyTextSeconds -= deltaTime;
			GuiElementDynamicText dynamicText = SingleComposer.GetDynamicText("playerMoneyText");
			if (dynamicText != null)
			{
				if (notifyPlayerMoneyTextSeconds <= 0.0)
				{
					dynamicText.Bounds.absFixedX = prevPlrAbsFixedX;
					dynamicText.Bounds.absFixedY = prevPlrAbsFixedY;
				}
				else
				{
					dynamicText.Bounds.absFixedX = prevPlrAbsFixedX + notifyPlayerMoneyTextSeconds * (capi.World.Rand.NextDouble() * 4.0 - 2.0);
					dynamicText.Bounds.absFixedY = prevPlrAbsFixedY + notifyPlayerMoneyTextSeconds * (capi.World.Rand.NextDouble() * 4.0 - 2.0);
				}
			}
		}
		if (!(notifyTraderMoneyTextSeconds > 0.0))
		{
			return;
		}
		notifyTraderMoneyTextSeconds -= deltaTime;
		GuiElementDynamicText dynamicText2 = SingleComposer.GetDynamicText("traderMoneyText");
		if (dynamicText2 != null)
		{
			if (notifyTraderMoneyTextSeconds <= 0.0)
			{
				dynamicText2.Bounds.absFixedX = prevPlrAbsFixedX;
				dynamicText2.Bounds.absFixedY = prevPlrAbsFixedY;
			}
			else
			{
				dynamicText2.Bounds.absFixedX = prevTdrAbsFixedX + notifyTraderMoneyTextSeconds * (capi.World.Rand.NextDouble() * 4.0 - 2.0);
				dynamicText2.Bounds.absFixedY = prevTdrAbsFixedY + notifyTraderMoneyTextSeconds * (capi.World.Rand.NextDouble() * 4.0 - 2.0);
			}
		}
	}
}
